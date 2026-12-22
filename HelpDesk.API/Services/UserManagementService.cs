using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Users;
using HelpDesk.API.Models;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements Admin-only employee account, role assignment, and activation management.
/// </summary>
public sealed class UserManagementService : IUserManagementService
{
    private static readonly Dictionary<string, string> CanonicalRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        [AppRoles.Requester] = AppRoles.Requester,
        [AppRoles.Assignee] = AppRoles.Assignee,
        [AppRoles.Admin] = AppRoles.Admin
    };

    private readonly HelpDeskDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly INotificationService _notificationService;
    private readonly IEmailService _emailService;
    private readonly IAuditService _auditService;
    private readonly ILogger<UserManagementService> _logger;

    public UserManagementService(
        HelpDeskDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        INotificationService notificationService,
        IEmailService emailService,
        IAuditService auditService,
        ILogger<UserManagementService> logger)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _notificationService = notificationService;
        _emailService = emailService;
        _auditService = auditService;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<UserManagementResult<UserResponseDto>> CreateUserAsync(
        CreateUserRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var email = request.Email?.Trim() ?? string.Empty;
        var firstName = request.FirstName?.Trim() ?? string.Empty;
        var lastName = request.LastName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(email) || email.Length > 256)
        {
            return UserManagementResult<UserResponseDto>.BadRequest("A valid email address is required.");
        }

        if (string.IsNullOrWhiteSpace(firstName) || firstName.Length > 100 ||
            string.IsNullOrWhiteSpace(lastName) || lastName.Length > 100)
        {
            return UserManagementResult<UserResponseDto>.BadRequest("Valid first and last names are required.");
        }

        if (string.IsNullOrEmpty(request.TemporaryPassword))
        {
            return UserManagementResult<UserResponseDto>.BadRequest("TemporaryPassword is required.");
        }

        if (!TryNormalizeRoles(request.Roles, out var roles, out var roleError))
        {
            return UserManagementResult<UserResponseDto>.BadRequest(roleError!);
        }

        var existingUser = await _userManager.FindByEmailAsync(email);
        if (existingUser is not null)
        {
            return UserManagementResult<UserResponseDto>.BadRequest("A user with the specified email already exists.");
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            IsActive = true,
            // The Admin-issued temporary password must be replaced at the user's first sign-in.
            MustChangePassword = true,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = null
        };

        // Wrap user creation and role assignment in one transaction so failures or cancellations roll back cleanly.
        UserResponseDto responseDto;
        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                // Canonical lock order:
                // 1. HelpDesk_AutoAssignment when creating an Assignee account
                // 2. HelpDesk_AdminMembership when creating an Admin account
                if (roles.Contains(AppRoles.Assignee, StringComparer.OrdinalIgnoreCase))
                {
                    await SqlServerTransactionHelper.AcquireAppLockAsync(
                        _dbContext,
                        transaction,
                        SqlServerTransactionHelper.AutoAssignmentLockName,
                        SqlServerTransactionHelper.DefaultLockTimeoutMs,
                        cancellationToken);
                }

                if (roles.Contains(AppRoles.Admin, StringComparer.OrdinalIgnoreCase))
                {
                    await SqlServerTransactionHelper.AcquireAppLockAsync(
                        _dbContext,
                        transaction,
                        SqlServerTransactionHelper.AdminMembershipLockName,
                        SqlServerTransactionHelper.DefaultLockTimeoutMs,
                        cancellationToken);
                }

                IdentityResult createResult;
                try
                {
                    createResult = await _userManager.CreateAsync(user, request.TemporaryPassword);
                }
                catch (DbUpdateException) when (!cancellationToken.IsCancellationRequested)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    _dbContext.ChangeTracker.Clear();
                    return UserManagementResult<UserResponseDto>.BadRequest("A user with the specified email already exists.");
                }

                if (!createResult.Succeeded)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    _dbContext.ChangeTracker.Clear();
                    var safeMessage = MapCreateFailureMessage(createResult);
                    _logger.LogWarning(
                        "User creation rejected with Identity error codes: {ErrorCodes}.",
                        string.Join(",", createResult.Errors.Select(e => e.Code)));
                    return UserManagementResult<UserResponseDto>.BadRequest(safeMessage);
                }

                cancellationToken.ThrowIfCancellationRequested();

                IdentityResult roleResult;
                try
                {
                    roleResult = await _userManager.AddToRolesAsync(user, roles);
                }
                catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    _dbContext.ChangeTracker.Clear();
                    _logger.LogError(
                        ex,
                        "Role assignment threw an exception during creation for user {UserId}. Rolled back user creation.",
                        user.Id);
                    return UserManagementResult<UserResponseDto>.Unexpected(
                        "Unable to assign one or more requested roles.");
                }

                if (!roleResult.Succeeded)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    _dbContext.ChangeTracker.Clear();
                    _logger.LogWarning(
                        "Role assignment failed during creation for user {UserId} with error codes: {ErrorCodes}. Rolled back user creation.",
                        user.Id,
                        string.Join(",", roleResult.Errors.Select(e => e.Code)));
                    return UserManagementResult<UserResponseDto>.BadRequest(
                        "Unable to assign one or more requested roles.");
                }

                _auditService.Record(
                    "Users",
                    "Created",
                    user.Id.ToString(),
                    email,
                    $"Account created with roles: {string.Join(", ", roles)}. The user must change the temporary password at first sign-in.");
                await _dbContext.SaveChangesAsync(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Created user {UserId} with roles [{Roles}].",
                    user.Id,
                    string.Join(",", roles));

                responseDto = MapToDto(user, roles);
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }

        await PostCommitEmailDispatcher.TryExecuteAsync(
            () => _emailService.SendAccountCreatedEmailAsync(user.Id, CancellationToken.None),
            _logger,
            EmailTypes.AccountCreated,
            user.Id);

        return UserManagementResult<UserResponseDto>.Success(responseDto);
    }

    /// <inheritdoc />
    public async Task<UserListResponseDto> GetUsersAsync(
        UserQueryParametersDto? queryParameters = null,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, queryParameters?.Page ?? UserQueryParametersDto.DefaultPage);
        var pageSize = Math.Clamp(
            queryParameters?.PageSize ?? UserQueryParametersDto.DefaultPageSize,
            1,
            UserQueryParametersDto.MaxPageSize);

        var query = _dbContext.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(queryParameters?.Search))
        {
            var search = queryParameters.Search.Trim();
            query = query.Where(u =>
                (u.Email != null && u.Email.Contains(search)) ||
                u.FirstName.Contains(search) ||
                u.LastName.Contains(search));
        }

        if (queryParameters?.IsActive is { } isActive)
        {
            query = query.Where(u => u.IsActive == isActive);
        }

        if (!string.IsNullOrWhiteSpace(queryParameters?.Role))
        {
            var roleFilter = queryParameters.Role.Trim();
            query = query.Where(u => _dbContext.UserRoles.Any(ur =>
                ur.UserId == u.Id &&
                _dbContext.Roles.Any(r => r.Id == ur.RoleId && r.Name == roleFilter)));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)pageSize);
        var skip = (long)(page - 1) * pageSize;

        if (totalCount == 0 || skip >= totalCount)
        {
            return new UserListResponseDto
            {
                Items = [],
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            };
        }

        var users = await query
            .OrderBy(u => u.Email)
            .ThenBy(u => u.Id)
            .Skip((int)skip)
            .Take(pageSize)
            .Select(u => new
            {
                u.Id,
                Email = u.Email ?? string.Empty,
                u.FirstName,
                u.LastName,
                u.IsActive,
                u.CreatedAtUtc,
                u.UpdatedAtUtc
            })
            .ToListAsync(cancellationToken);

        var userIds = users.Select(u => u.Id).ToList();
        var userRoleRows = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where userIds.Contains(ur.UserId) && r.Name != null
            select new { ur.UserId, RoleName = r.Name! }
        ).ToListAsync(cancellationToken);

        var rolesByUserId = userRoleRows
            .GroupBy(x => x.UserId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)g
                    .Select(x => x.RoleName)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList());

        var items = users
            .Select(u => new UserResponseDto
            {
                UserId = u.Id,
                Email = u.Email,
                FirstName = u.FirstName,
                LastName = u.LastName,
                IsActive = u.IsActive,
                Roles = rolesByUserId.TryGetValue(u.Id, out var userRoles) ? userRoles : [],
                CreatedAtUtc = u.CreatedAtUtc,
                UpdatedAtUtc = u.UpdatedAtUtc
            })
            .ToList();

        return new UserListResponseDto
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        };
    }

    /// <inheritdoc />
    public async Task<UserManagementResult<UserResponseDto>> GetUserByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return UserManagementResult<UserResponseDto>.NotFound("User account was not found.");
        }

        var user = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.Id,
                Email = u.Email ?? string.Empty,
                u.FirstName,
                u.LastName,
                u.IsActive,
                u.CreatedAtUtc,
                u.UpdatedAtUtc
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return UserManagementResult<UserResponseDto>.NotFound("User account was not found.");
        }

        var roles = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == userId && r.Name != null
            orderby r.Name
            select r.Name!
        ).ToListAsync(cancellationToken);

        return UserManagementResult<UserResponseDto>.Success(new UserResponseDto
        {
            UserId = user.Id,
            Email = user.Email,
            FirstName = user.FirstName,
            LastName = user.LastName,
            IsActive = user.IsActive,
            Roles = roles,
            CreatedAtUtc = user.CreatedAtUtc,
            UpdatedAtUtc = user.UpdatedAtUtc
        });
    }

    /// <inheritdoc />
    public async Task<UserManagementResult<UserResponseDto>> UpdateUserAsync(
        Guid userId,
        UpdateUserRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty)
        {
            return UserManagementResult<UserResponseDto>.NotFound("User account was not found.");
        }

        var firstName = request.FirstName?.Trim() ?? string.Empty;
        var lastName = request.LastName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(firstName) || firstName.Length > 100 ||
            string.IsNullOrWhiteSpace(lastName) || lastName.Length > 100)
        {
            return UserManagementResult<UserResponseDto>.BadRequest("Valid first and last names are required.");
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return UserManagementResult<UserResponseDto>.NotFound("User account was not found.");
        }

        // UserManager.UpdateAsync saves on its own, so it must run inside this transaction. That way the
        // profile change and its audit entry commit together, or neither does.
        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                user.FirstName = firstName;
                user.LastName = lastName;
                user.UpdatedAtUtc = DateTimeOffset.UtcNow;

                var updateResult = await _userManager.UpdateAsync(user);
                if (!updateResult.Succeeded)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    _dbContext.ChangeTracker.Clear();
                    _logger.LogWarning(
                        "Profile update failed for user {UserId} with error codes: {ErrorCodes}.",
                        userId,
                        string.Join(",", updateResult.Errors.Select(e => e.Code)));
                    return UserManagementResult<UserResponseDto>.BadRequest("Unable to update the user profile.");
                }

                _auditService.Record("Users", "Updated", user.Id.ToString(), user.Email, "Profile name updated.");
                await _dbContext.SaveChangesAsync(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }

        var roles = await _userManager.GetRolesAsync(user);
        return UserManagementResult<UserResponseDto>.Success(MapToDto(user, roles));
    }

    /// <inheritdoc />
    public async Task<UserManagementResult<UserResponseDto>> UpdateUserRolesAsync(
        Guid userId,
        UpdateUserRolesRequestDto request,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty)
        {
            return UserManagementResult<UserResponseDto>.NotFound("User account was not found.");
        }

        if (!TryNormalizeRoles(request.Roles, out var requestedRoles, out var roleError))
        {
            return UserManagementResult<UserResponseDto>.BadRequest(roleError!);
        }

        // Canonical lock order: acquire HelpDesk_AutoAssignment first (coordinating Assignee eligibility),
        // then HelpDesk_AdminMembership (protecting Admin membership invariants).
        UserResponseDto responseDto;
        bool rolesChanged;
        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                await AcquireEligibilityAndAdminLocksAsync(transaction, cancellationToken);

                var user = await _userManager.FindByIdAsync(userId.ToString());
                if (user is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return UserManagementResult<UserResponseDto>.NotFound("User account was not found.");
                }

                var currentRoles = await _userManager.GetRolesAsync(user);
                var willKeepAdminRole = requestedRoles.Contains(AppRoles.Admin, StringComparer.OrdinalIgnoreCase);

                if (user.Id == actorUserId && !willKeepAdminRole)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    _dbContext.ChangeTracker.Clear();
                    return UserManagementResult<UserResponseDto>.BadRequest(
                        "Administrators cannot remove their own Admin role.");
                }

                var isCurrentlyActiveAdmin =
                    user.IsActive && currentRoles.Contains(AppRoles.Admin, StringComparer.OrdinalIgnoreCase);

                if (isCurrentlyActiveAdmin && !willKeepAdminRole)
                {
                    var otherActiveAdmins = await CountOtherActiveAdminsAsync(user.Id, cancellationToken);
                    if (otherActiveAdmins == 0)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        _dbContext.ChangeTracker.Clear();
                        return UserManagementResult<UserResponseDto>.BadRequest(
                            "Cannot remove the Admin role from the last active administrator.");
                    }
                }

                var rolesToRemove = currentRoles
                    .Except(requestedRoles, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var rolesToAdd = requestedRoles
                    .Except(currentRoles, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                rolesChanged = rolesToRemove.Count > 0 || rolesToAdd.Count > 0;

                if (rolesToRemove.Count > 0)
                {
                    var removeResult = await _userManager.RemoveFromRolesAsync(user, rolesToRemove);
                    if (!removeResult.Succeeded)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        _dbContext.ChangeTracker.Clear();
                        _logger.LogWarning(
                            "Role removal failed for user {UserId} with error codes: {ErrorCodes}.",
                            user.Id,
                            string.Join(",", removeResult.Errors.Select(e => e.Code)));
                        return UserManagementResult<UserResponseDto>.BadRequest("Unable to update user roles.");
                    }
                }

                if (rolesToAdd.Count > 0)
                {
                    var addResult = await _userManager.AddToRolesAsync(user, rolesToAdd);
                    if (!addResult.Succeeded)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        _dbContext.ChangeTracker.Clear();
                        _logger.LogWarning(
                            "Role addition failed for user {UserId} with error codes: {ErrorCodes}.",
                            user.Id,
                            string.Join(",", addResult.Errors.Select(e => e.Code)));
                        return UserManagementResult<UserResponseDto>.BadRequest("Unable to update user roles.");
                    }
                }

                if (rolesChanged)
                {
                    var updatedAtUtc = DateTimeOffset.UtcNow;
                    user.UpdatedAtUtc = updatedAtUtc;

                    var updateResult = await _userManager.UpdateAsync(user);
                    if (!updateResult.Succeeded)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        _dbContext.ChangeTracker.Clear();
                        return UserManagementResult<UserResponseDto>.BadRequest("Unable to update user roles.");
                    }

                    var stampResult = await _userManager.UpdateSecurityStampAsync(user);
                    if (!stampResult.Succeeded)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        _dbContext.ChangeTracker.Clear();
                        return UserManagementResult<UserResponseDto>.Unexpected(
                            "Unable to invalidate existing authentication tokens.");
                    }

                    _auditService.Record(
                        "Users",
                        "RolesChanged",
                        user.Id.ToString(),
                        user.Email,
                        $"Roles set to: {string.Join(", ", requestedRoles)}.");

                    await _notificationService.StageUserNotificationAsync(
                        user.Id,
                        actorUserId,
                        "Account Roles Updated",
                        "Your account roles have been updated.",
                        NotificationTypes.UserRolesChanged,
                        updatedAtUtc,
                        cancellationToken);

                    await _dbContext.SaveChangesAsync(cancellationToken);

                    _logger.LogInformation(
                        "Updated roles for user {UserId} to [{Roles}].",
                        user.Id,
                        string.Join(",", requestedRoles));
                }

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                var updatedRoles = await _userManager.GetRolesAsync(user);
                responseDto = MapToDto(user, updatedRoles);
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }

        if (rolesChanged)
        {
            await PostCommitEmailDispatcher.TryExecuteAsync(
                () => _emailService.SendUserRolesChangedEmailAsync(userId, actorUserId, CancellationToken.None),
                _logger,
                EmailTypes.UserRolesChanged,
                userId);
        }

        return UserManagementResult<UserResponseDto>.Success(responseDto);
    }

    /// <inheritdoc />
    public async Task<UserManagementResult<UserResponseDto>> UpdateUserStatusAsync(
        Guid userId,
        UpdateUserStatusRequestDto request,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty)
        {
            return UserManagementResult<UserResponseDto>.NotFound("User account was not found.");
        }

        if (!request.IsActive.HasValue)
        {
            return UserManagementResult<UserResponseDto>.BadRequest("IsActive is required.");
        }

        var targetIsActive = request.IsActive.Value;

        // Canonical lock order: acquire HelpDesk_AutoAssignment first (coordinating Assignee active status),
        // then HelpDesk_AdminMembership (protecting Admin membership invariants).
        UserResponseDto responseDto;
        bool statusChanged;
        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                await AcquireEligibilityAndAdminLocksAsync(transaction, cancellationToken);

                var user = await _userManager.FindByIdAsync(userId.ToString());
                if (user is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return UserManagementResult<UserResponseDto>.NotFound("User account was not found.");
                }

                if (user.Id == actorUserId && !targetIsActive)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    _dbContext.ChangeTracker.Clear();
                    return UserManagementResult<UserResponseDto>.BadRequest(
                        "Administrators cannot deactivate their own account.");
                }

                var roles = await _userManager.GetRolesAsync(user);
                var isCurrentlyActiveAdmin =
                    user.IsActive && roles.Contains(AppRoles.Admin, StringComparer.OrdinalIgnoreCase);

                if (!targetIsActive && isCurrentlyActiveAdmin)
                {
                    var otherActiveAdmins = await CountOtherActiveAdminsAsync(user.Id, cancellationToken);
                    if (otherActiveAdmins == 0)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        _dbContext.ChangeTracker.Clear();
                        return UserManagementResult<UserResponseDto>.BadRequest(
                            "Cannot deactivate the last active administrator account.");
                    }
                }

                statusChanged = user.IsActive != targetIsActive;
                if (statusChanged)
                {
                    var updatedAtUtc = DateTimeOffset.UtcNow;
                    var wasActive = user.IsActive;

                    // Stage deactivation while user.IsActive is still true in AspNetUsers so active-user
                    // notification validation succeeds inside the same transaction before deactivation persists.
                    if (!targetIsActive && wasActive)
                    {
                        await _notificationService.StageUserNotificationAsync(
                            user.Id,
                            actorUserId,
                            "Account Deactivated",
                            "Your account has been deactivated. Contact an administrator if you believe this is a mistake.",
                            NotificationTypes.AccountDeactivated,
                            updatedAtUtc,
                            cancellationToken);
                    }

                    user.IsActive = targetIsActive;
                    user.UpdatedAtUtc = updatedAtUtc;

                    var updateResult = await _userManager.UpdateAsync(user);
                    if (!updateResult.Succeeded)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        _dbContext.ChangeTracker.Clear();
                        return UserManagementResult<UserResponseDto>.BadRequest("Unable to update account status.");
                    }

                    var stampResult = await _userManager.UpdateSecurityStampAsync(user);
                    if (!stampResult.Succeeded)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        _dbContext.ChangeTracker.Clear();
                        return UserManagementResult<UserResponseDto>.Unexpected(
                            "Unable to invalidate existing authentication tokens.");
                    }

                    _auditService.Record(
                        "Users",
                        "StatusChanged",
                        user.Id.ToString(),
                        user.Email,
                        targetIsActive ? "Account activated." : "Account deactivated.");

                    if (targetIsActive && !wasActive)
                    {
                        await _notificationService.StageUserNotificationAsync(
                            user.Id,
                            actorUserId,
                            "Account Activated",
                            "Your account has been activated.",
                            NotificationTypes.AccountActivated,
                            updatedAtUtc,
                            cancellationToken);
                    }

                    await _dbContext.SaveChangesAsync(cancellationToken);

                    _logger.LogInformation(
                        "Updated active status for user {UserId} to {IsActive}.",
                        user.Id,
                        user.IsActive);
                }

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                responseDto = MapToDto(user, roles);
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                _dbContext.ChangeTracker.Clear();
                throw;
            }
        }

        if (statusChanged)
        {
            await PostCommitEmailDispatcher.TryExecuteAsync(
                () => _emailService.SendAccountStatusChangedEmailAsync(userId, targetIsActive, actorUserId, CancellationToken.None),
                _logger,
                targetIsActive ? EmailTypes.AccountActivated : EmailTypes.AccountDeactivated,
                userId);
        }

        return UserManagementResult<UserResponseDto>.Success(responseDto);
    }

    /// <summary>
    /// Acquires transaction-owned SQL Server application locks in canonical order:
    /// 1. HelpDesk_AutoAssignment (coordinates Assignee eligibility with ticket assignment services)
    /// 2. HelpDesk_AdminMembership (guards Admin role and active Admin account invariants)
    /// </summary>
    private async Task AcquireEligibilityAndAdminLocksAsync(
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        await SqlServerTransactionHelper.AcquireAppLockAsync(
            _dbContext,
            transaction,
            SqlServerTransactionHelper.AutoAssignmentLockName,
            SqlServerTransactionHelper.DefaultLockTimeoutMs,
            cancellationToken);

        await SqlServerTransactionHelper.AcquireAppLockAsync(
            _dbContext,
            transaction,
            SqlServerTransactionHelper.AdminMembershipLockName,
            SqlServerTransactionHelper.DefaultLockTimeoutMs,
            cancellationToken);
    }

    private async Task<int> CountOtherActiveAdminsAsync(
        Guid excludedUserId,
        CancellationToken cancellationToken)
    {
        var normalizedAdminName = AppRoles.Admin.ToUpperInvariant();
        var adminRoleId = await _dbContext.Roles
            .AsNoTracking()
            .Where(r => r.NormalizedName == normalizedAdminName)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (!adminRoleId.HasValue)
        {
            return 0;
        }

        return await (
            from u in _dbContext.Users.AsNoTracking()
            join ur in _dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            where u.IsActive && u.Id != excludedUserId && ur.RoleId == adminRoleId.Value
            select u.Id
        ).CountAsync(cancellationToken);
    }

    private static bool TryNormalizeRoles(
        IEnumerable<string>? requestedRoles,
        out List<string> canonicalRoles,
        out string? errorMessage)
    {
        canonicalRoles = [];
        if (requestedRoles is null)
        {
            errorMessage = "At least one role must be supplied.";
            return false;
        }

        var rawRoles = requestedRoles.ToList();
        if (rawRoles.Count == 0)
        {
            errorMessage = "At least one role must be supplied.";
            return false;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawRole in rawRoles)
        {
            if (string.IsNullOrWhiteSpace(rawRole))
            {
                errorMessage = "Role names must not be empty.";
                return false;
            }

            var trimmed = rawRole.Trim();
            if (!CanonicalRoles.TryGetValue(trimmed, out var canonicalRole))
            {
                errorMessage =
                    $"Only the application roles {AppRoles.Requester}, {AppRoles.Assignee}, and {AppRoles.Admin} are permitted.";
                return false;
            }

            if (!seen.Add(canonicalRole))
            {
                errorMessage = "Duplicate role names are not permitted.";
                return false;
            }

            canonicalRoles.Add(canonicalRole);
        }

        errorMessage = null;
        return true;
    }

    private static string MapCreateFailureMessage(IdentityResult result)
    {
        if (result.Errors.Any(e =>
                e.Code is "DuplicateEmail" or "DuplicateUserName"))
        {
            return "A user with the specified email already exists.";
        }

        if (result.Errors.Any(e => e.Code.StartsWith("Password", StringComparison.Ordinal)))
        {
            return "Temporary password does not meet password complexity requirements.";
        }

        return "Unable to create the user account.";
    }

    private static UserResponseDto MapToDto(ApplicationUser user, IEnumerable<string> roles) =>
        new()
        {
            UserId = user.Id,
            Email = user.Email ?? string.Empty,
            FirstName = user.FirstName,
            LastName = user.LastName,
            IsActive = user.IsActive,
            Roles = roles.OrderBy(r => r, StringComparer.Ordinal).ToList(),
            CreatedAtUtc = user.CreatedAtUtc,
            UpdatedAtUtc = user.UpdatedAtUtc
        };
}
