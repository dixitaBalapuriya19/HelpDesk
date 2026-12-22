using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Linq.Expressions;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Reimbursements;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements expense reimbursement creation, retrieval, pre-approval updates, and domain validation.
/// </summary>
public sealed class ReimbursementService : IReimbursementService
{
    public const string RequiredCategoryName = "Finance & Payroll";
    public const string RequiredSubCategoryName = "Expense Reimbursement";
    public const int MaxDescriptionLength = 1000;
    public const decimal MaxDatabaseAmount = 9_999_999_999_999_999.99m;

    private static readonly Expression<Func<ReimbursementDetail, ReimbursementDetailResponseDto>> ReimbursementProjection =
        r => new ReimbursementDetailResponseDto
        {
            Id = r.Id,
            TicketId = r.TicketId,
            TicketNumber = r.Ticket.TicketNumber,
            TicketTitle = r.Ticket.Title,
            TicketStatus = r.Ticket.Status,
            CategoryName = r.Ticket.SubCategory.Category.Name,
            SubCategoryName = r.Ticket.SubCategory.Name,
            RequestedAmount = r.RequestedAmount,
            ApprovedAmount = r.ApprovedAmount,
            ExpenseDescription = r.ExpenseDescription,
            ExpenseDate = r.ExpenseDate,
            CreatedAtUtc = r.CreatedAtUtc,
            UpdatedAtUtc = r.UpdatedAtUtc
        };

    private readonly HelpDeskDbContext _dbContext;
    private readonly INotificationService _notificationService;
    private readonly ILogger<ReimbursementService> _logger;
    private readonly IAuditService _auditService;

    public ReimbursementService(
        HelpDeskDbContext dbContext,
        INotificationService notificationService,
        ILogger<ReimbursementService> logger,
        IAuditService auditService)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _logger = logger;
        _auditService = auditService;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ReimbursementDetailResponseDto>> CreateReimbursementAsync(
        Guid ticketId,
        CreateReimbursementDetailRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeExpenseInputs(
                request.RequestedAmount,
                request.ExpenseDescription,
                request.ExpenseDate,
                out var normalizedAmount,
                out var normalizedDescription,
                out var expenseDate,
                out var validationError))
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(validationError!);
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.Forbidden(
                "User account is inactive or does not exist.");
        }

        var isAdmin = roles.Contains(AppRoles.Admin);
        var isRequester = roles.Contains(AppRoles.Requester);
        var isAssignee = roles.Contains(AppRoles.Assignee);

        if (!isAdmin && !isRequester)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.Forbidden(
                "Only an administrator or the ticket's requester can create reimbursement details.");
        }

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Ticket was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        ReimbursementDetail? detail = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        try
        {
            // Level-3 per-ticket lock coordinates cleanly with ApprovalService and TicketStatusService.
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                $"HelpDesk_TicketAssignment:{ticketId:N}",
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var ticketInfo = await _dbContext.Tickets
                .AsNoTracking()
                .Where(t => t.Id == ticketId)
                .Select(t => new
                {
                    t.Id,
                    t.TicketNumber,
                    t.RequesterId,
                    t.AssignedToId,
                    t.Status,
                    CategoryName = t.SubCategory.Category.Name,
                    SubCategoryName = t.SubCategory.Name
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (ticketInfo is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Ticket was not found.");
            }

            var canViewTicket = isAdmin ||
                                (isRequester && ticketInfo.RequesterId == currentUserId) ||
                                (isAssignee && ticketInfo.AssignedToId == currentUserId);

            if (!canViewTicket)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Ticket was not found.");
            }

            if (!isAdmin && ticketInfo.RequesterId != currentUserId)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.Forbidden(
                    "Only an administrator or the ticket's requester can create reimbursement details.");
            }

            if (!IsExpenseReimbursementCategory(ticketInfo.CategoryName, ticketInfo.SubCategoryName))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(
                    "Reimbursement details are supported only for Finance & Payroll - Expense Reimbursement tickets.");
            }

            if (ticketInfo.Status != TicketStatus.New &&
                ticketInfo.Status != TicketStatus.InProgress &&
                ticketInfo.Status != TicketStatus.Blocked)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(
                    $"Cannot create reimbursement details when ticket status is '{ticketInfo.Status}'.");
            }

            var alreadyExists = await _dbContext.ReimbursementDetails
                .AsNoTracking()
                .AnyAsync(r => r.TicketId == ticketInfo.Id, cancellationToken);

            if (alreadyExists)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(
                    "Reimbursement details already exist for this ticket.");
            }

            var utcNow = DateTimeOffset.UtcNow;

            detail = new ReimbursementDetail
            {
                Id = Guid.NewGuid(),
                TicketId = ticketInfo.Id,
                RequestedAmount = normalizedAmount,
                ApprovedAmount = null,
                ExpenseDescription = normalizedDescription,
                ExpenseDate = expenseDate,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = null
            };

            _dbContext.ReimbursementDetails.Add(detail);

            IReadOnlyCollection<Guid> candidateUserIds = ticketInfo.AssignedToId.HasValue
                ? [ticketInfo.RequesterId, ticketInfo.AssignedToId.Value]
                : [ticketInfo.RequesterId];

            stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                ticketInfo.Id,
                candidateUserIds,
                includeActiveAdmins: false,
                excludedUserIds: [currentUserId],
                title: "Reimbursement submitted",
                message: $"Reimbursement details submitted for ticket {ticketInfo.TicketNumber}.",
                notificationType: NotificationTypes.ReimbursementCreated,
                createdAtUtc: utcNow,
                cancellationToken);

            // Amounts and descriptions are intentionally left out of the audit trail.
            _auditService.Record(
                "Reimbursements",
                "Created",
                ticketId.ToString(),
                ticketInfo.TicketNumber,
                "Reimbursement details submitted.");

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (!cancellationToken.IsCancellationRequested &&
                                               SqlServerTransactionHelper.IsUniqueConstraintViolation(ex))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                DetachReimbursementArtifacts(stagedNotifications, detail);
                return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(
                    "Reimbursement details already exist for this ticket.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Created reimbursement detail {ReimbursementDetailId} for ticket {TicketId} by user {UserId}.",
                detail.Id,
                detail.TicketId,
                currentUserId);

            var createdDto = await LoadReimbursementDtoAsync(detail.TicketId, cancellationToken);
            return createdDto is null
                ? TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Reimbursement details were not found.")
                : TicketOperationResult<ReimbursementDetailResponseDto>.Success(createdDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            DetachReimbursementArtifacts(stagedNotifications, detail);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ReimbursementDetailResponseDto>> GetReimbursementByTicketIdAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Reimbursement details were not found.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Reimbursement details were not found.");
        }

        var visibleTicketIds = TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .Where(t => t.Id == ticketId)
            .Select(t => t.Id);

        var dto = await _dbContext.ReimbursementDetails
            .AsNoTracking()
            .Where(r => r.TicketId == ticketId && visibleTicketIds.Contains(r.TicketId))
            .Select(ReimbursementProjection)
            .FirstOrDefaultAsync(cancellationToken);

        if (dto is null ||
            !IsExpenseReimbursementCategory(dto.CategoryName, dto.SubCategoryName))
        {
            var ticketIsVisible = await visibleTicketIds.AnyAsync(cancellationToken);
            return ticketIsVisible
                ? TicketOperationResult<ReimbursementDetailResponseDto>.Success(null!)
                : TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Reimbursement details were not found.");
        }

        var threshold = await SystemSettingsService.GetEffectiveReimbursementThresholdAsync(
            _dbContext,
            cancellationToken);

        return TicketOperationResult<ReimbursementDetailResponseDto>.Success(new ReimbursementDetailResponseDto
        {
            Id = dto.Id,
            TicketId = dto.TicketId,
            TicketNumber = dto.TicketNumber,
            TicketTitle = dto.TicketTitle,
            TicketStatus = dto.TicketStatus,
            CategoryName = dto.CategoryName,
            SubCategoryName = dto.SubCategoryName,
            RequestedAmount = dto.RequestedAmount,
            ApprovedAmount = dto.ApprovedAmount,
            ApprovalThreshold = threshold,
            ExceedsApprovalThreshold = dto.RequestedAmount > threshold,
            ExpenseDescription = dto.ExpenseDescription,
            ExpenseDate = dto.ExpenseDate,
            CreatedAtUtc = dto.CreatedAtUtc,
            UpdatedAtUtc = dto.UpdatedAtUtc
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ReimbursementDetailResponseDto>> UpdateReimbursementAsync(
        Guid ticketId,
        UpdateReimbursementDetailRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeExpenseInputs(
                request.RequestedAmount,
                request.ExpenseDescription,
                request.ExpenseDate,
                out var normalizedAmount,
                out var normalizedDescription,
                out var expenseDate,
                out var validationError))
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(validationError!);
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.Forbidden(
                "User account is inactive or does not exist.");
        }

        var isAdmin = roles.Contains(AppRoles.Admin);
        var isRequester = roles.Contains(AppRoles.Requester);
        var isAssignee = roles.Contains(AppRoles.Assignee);

        if (!isAdmin && !isRequester)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.Forbidden(
                "Only an administrator or the ticket's requester can update reimbursement details.");
        }

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Ticket was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        ReimbursementDetail? detail = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                $"HelpDesk_TicketAssignment:{ticketId:N}",
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var ticketInfo = await _dbContext.Tickets
                .AsNoTracking()
                .Where(t => t.Id == ticketId)
                .Select(t => new
                {
                    t.Id,
                    t.TicketNumber,
                    t.RequesterId,
                    t.AssignedToId,
                    t.Status,
                    CategoryName = t.SubCategory.Category.Name,
                    SubCategoryName = t.SubCategory.Name
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (ticketInfo is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Ticket was not found.");
            }

            var canViewTicket = isAdmin ||
                                (isRequester && ticketInfo.RequesterId == currentUserId) ||
                                (isAssignee && ticketInfo.AssignedToId == currentUserId);

            if (!canViewTicket)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Ticket was not found.");
            }

            if (!isAdmin && ticketInfo.RequesterId != currentUserId)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.Forbidden(
                    "Only an administrator or the ticket's requester can update reimbursement details.");
            }

            if (!IsExpenseReimbursementCategory(ticketInfo.CategoryName, ticketInfo.SubCategoryName))
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(
                    "Reimbursement details are supported only for Finance & Payroll - Expense Reimbursement tickets.");
            }

            detail = await _dbContext.ReimbursementDetails
                .FirstOrDefaultAsync(r => r.TicketId == ticketInfo.Id, cancellationToken);

            if (detail is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<ReimbursementDetailResponseDto>.NotFound(
                    "Reimbursement details were not found for this ticket.");
            }

            if (ticketInfo.Status != TicketStatus.New &&
                ticketInfo.Status != TicketStatus.InProgress &&
                ticketInfo.Status != TicketStatus.Blocked)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, detail);
                return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(
                    $"Cannot update reimbursement details when ticket status is '{ticketInfo.Status}'.");
            }

            if (detail.ApprovedAmount.HasValue)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, detail);
                return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(
                    "Reimbursement details cannot be modified after an approved amount has been set.");
            }

            var blockingApprovalExists = await _dbContext.Approvals
                .AsNoTracking()
                .AnyAsync(
                    a => a.TicketId == ticketInfo.Id &&
                         (a.ApprovalStatus == ApprovalStatus.Pending || a.ApprovalStatus == ApprovalStatus.Approved),
                    cancellationToken);

            if (blockingApprovalExists)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, detail);
                return TicketOperationResult<ReimbursementDetailResponseDto>.BadRequest(
                    "Reimbursement details cannot be modified while an approval is pending or after approval.");
            }

            if (detail.RequestedAmount == normalizedAmount &&
                string.Equals(detail.ExpenseDescription, normalizedDescription, StringComparison.Ordinal) &&
                detail.ExpenseDate == expenseDate)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, detail);

                var currentDto = await LoadReimbursementDtoAsync(detail.TicketId, cancellationToken);
                return currentDto is null
                    ? TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Reimbursement details were not found.")
                    : TicketOperationResult<ReimbursementDetailResponseDto>.Success(currentDto);
            }

            var utcNow = DateTimeOffset.UtcNow;

            detail.RequestedAmount = normalizedAmount;
            detail.ExpenseDescription = normalizedDescription;
            detail.ExpenseDate = expenseDate;
            detail.UpdatedAtUtc = utcNow;

            IReadOnlyCollection<Guid> candidateUserIds = ticketInfo.AssignedToId.HasValue
                ? [ticketInfo.RequesterId, ticketInfo.AssignedToId.Value]
                : [ticketInfo.RequesterId];

            stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                ticketInfo.Id,
                candidateUserIds,
                includeActiveAdmins: false,
                excludedUserIds: [currentUserId],
                title: "Reimbursement updated",
                message: $"Reimbursement details updated for ticket {ticketInfo.TicketNumber}.",
                notificationType: NotificationTypes.ReimbursementUpdated,
                createdAtUtc: utcNow,
                cancellationToken);

            _auditService.Record(
                "Reimbursements",
                "Updated",
                ticketId.ToString(),
                ticketInfo.TicketNumber,
                "Reimbursement details updated.");

            await _dbContext.SaveChangesAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Updated reimbursement detail {ReimbursementDetailId} for ticket {TicketId} by user {UserId}.",
                detail.Id,
                detail.TicketId,
                currentUserId);

            var updatedDto = await LoadReimbursementDtoAsync(detail.TicketId, cancellationToken);
            return updatedDto is null
                ? TicketOperationResult<ReimbursementDetailResponseDto>.NotFound("Reimbursement details were not found.")
                : TicketOperationResult<ReimbursementDetailResponseDto>.Success(updatedDto);
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            DetachReimbursementArtifacts(stagedNotifications, detail);
            throw;
        }
    }

    private void DetachReimbursementArtifacts(
        IReadOnlyList<Notification> notifications,
        ReimbursementDetail? detail)
    {
        foreach (var notification in notifications)
        {
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, notification);
        }

        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, detail);
    }

    internal static bool IsExpenseReimbursementCategory(string? categoryName, string? subCategoryName) =>
        string.Equals(categoryName?.Trim(), RequiredCategoryName, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(subCategoryName?.Trim(), RequiredSubCategoryName, StringComparison.OrdinalIgnoreCase);

    internal static bool TryValidateCurrencyAmount(
        decimal amount,
        string fieldName,
        out decimal normalizedAmount,
        out string? errorMessage)
    {
        if (amount <= 0m)
        {
            normalizedAmount = 0m;
            errorMessage = $"{fieldName} must be greater than zero.";
            return false;
        }

        if (amount > MaxDatabaseAmount)
        {
            normalizedAmount = 0m;
            errorMessage = $"{fieldName} exceeds the maximum supported decimal(18,2) limit.";
            return false;
        }

        var rounded = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (rounded != amount)
        {
            normalizedAmount = 0m;
            errorMessage = $"{fieldName} must not have more than two decimal places.";
            return false;
        }

        normalizedAmount = rounded;
        errorMessage = null;
        return true;
    }

    internal static IEnumerable<ValidationResult> ValidateExpenseInputs(
        decimal? requestedAmount,
        string? expenseDescription,
        DateTimeOffset? expenseDate)
    {
        if (!requestedAmount.HasValue)
        {
            yield return new ValidationResult("RequestedAmount is required.", ["RequestedAmount"]);
        }
        else if (!TryValidateCurrencyAmount(requestedAmount.Value, "RequestedAmount", out _, out var amountError))
        {
            yield return new ValidationResult(amountError!, ["RequestedAmount"]);
        }

        var trimmedDescription = expenseDescription?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedDescription))
        {
            yield return new ValidationResult("ExpenseDescription is required.", ["ExpenseDescription"]);
        }
        else if (trimmedDescription.Length > MaxDescriptionLength)
        {
            yield return new ValidationResult(
                $"ExpenseDescription must not exceed {MaxDescriptionLength} characters.",
                ["ExpenseDescription"]);
        }

        if (!expenseDate.HasValue)
        {
            yield return new ValidationResult("ExpenseDate is required.", ["ExpenseDate"]);
        }
        else if (expenseDate.Value.UtcDateTime.Date > DateTimeOffset.UtcNow.UtcDateTime.Date)
        {
            yield return new ValidationResult(
                "ExpenseDate cannot be a future UTC calendar date.",
                ["ExpenseDate"]);
        }
    }

    private static bool TryNormalizeExpenseInputs(
        decimal? requestedAmount,
        string? rawDescription,
        DateTimeOffset? rawExpenseDate,
        out decimal normalizedAmount,
        out string normalizedDescription,
        out DateTimeOffset expenseDate,
        out string? errorMessage)
    {
        normalizedAmount = 0m;
        normalizedDescription = string.Empty;
        expenseDate = default;

        if (!requestedAmount.HasValue)
        {
            errorMessage = "RequestedAmount is required.";
            return false;
        }

        if (!TryValidateCurrencyAmount(requestedAmount.Value, "RequestedAmount", out normalizedAmount, out errorMessage))
        {
            return false;
        }

        normalizedDescription = rawDescription?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedDescription))
        {
            errorMessage = "ExpenseDescription is required.";
            return false;
        }

        if (normalizedDescription.Length > MaxDescriptionLength)
        {
            errorMessage = $"ExpenseDescription must not exceed {MaxDescriptionLength} characters.";
            return false;
        }

        if (!rawExpenseDate.HasValue)
        {
            errorMessage = "ExpenseDate is required.";
            return false;
        }

        if (rawExpenseDate.Value.UtcDateTime.Date > DateTimeOffset.UtcNow.UtcDateTime.Date)
        {
            errorMessage = "ExpenseDate cannot be a future UTC calendar date.";
            return false;
        }

        expenseDate = rawExpenseDate.Value;
        errorMessage = null;
        return true;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AdminReimbursementListResponseDto>> GetAdminReimbursementsAsync(
        ReimbursementListQueryParametersDto queryParameters,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queryParameters);
        cancellationToken.ThrowIfCancellationRequested();

        if (queryParameters.Page < 1)
        {
            return TicketOperationResult<AdminReimbursementListResponseDto>.BadRequest("Page must be at least 1.");
        }

        if (queryParameters.PageSize < 1)
        {
            return TicketOperationResult<AdminReimbursementListResponseDto>.BadRequest("PageSize must be at least 1.");
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<AdminReimbursementListResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive || !roles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<AdminReimbursementListResponseDto>.Forbidden(
                "Only active administrators can view reimbursements.");
        }

        IQueryable<ReimbursementDetail> query = _dbContext.ReimbursementDetails.AsNoTracking();

        if (queryParameters.CreatedFromUtc.HasValue)
        {
            var from = queryParameters.CreatedFromUtc.Value;
            query = query.Where(r => r.CreatedAtUtc >= from);
        }

        if (queryParameters.CreatedToUtc.HasValue)
        {
            var to = queryParameters.CreatedToUtc.Value;
            query = query.Where(r => r.CreatedAtUtc <= to);
        }

        if (queryParameters.ExpenseFromUtc.HasValue)
        {
            var from = queryParameters.ExpenseFromUtc.Value;
            query = query.Where(r => r.ExpenseDate >= from);
        }

        if (queryParameters.ExpenseToUtc.HasValue)
        {
            var to = queryParameters.ExpenseToUtc.Value;
            query = query.Where(r => r.ExpenseDate <= to);
        }

        query = ApplyRequestStatusFilter(_dbContext, query, queryParameters.Status);

        var pageSize = Math.Min(queryParameters.PageSize, ReimbursementListQueryParametersDto.MaxPageSize);
        var page = queryParameters.Page;
        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

        var rows = totalCount == 0
            ? []
            : await query
                .OrderByDescending(r => r.CreatedAtUtc)
                .ThenByDescending(r => r.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(r => new
                {
                    r.Id,
                    r.TicketId,
                    TicketNumber = r.Ticket.TicketNumber,
                    TicketTitle = r.Ticket.Title,
                    RequesterName = (r.Ticket.Requester.FirstName + " " + r.Ticket.Requester.LastName).Trim(),
                    r.RequestedAmount,
                    r.ApprovedAmount,
                    r.ExpenseDate,
                    r.CreatedAtUtc,
                    LatestApprovalStatus = _dbContext.Approvals
                        .Where(a => a.TicketId == r.TicketId)
                        .OrderByDescending(a => a.RequestedAtUtc)
                        .ThenByDescending(a => a.Id)
                        .Select(a => (ApprovalStatus?)a.ApprovalStatus)
                        .FirstOrDefault()
                })
                .ToListAsync(cancellationToken);

        var items = rows.Select(r => new AdminReimbursementListItemDto
        {
            Id = r.Id,
            TicketId = r.TicketId,
            TicketNumber = r.TicketNumber,
            TicketTitle = r.TicketTitle,
            RequesterName = r.RequesterName,
            RequestStatus = ToRequestStatus(r.LatestApprovalStatus),
            RequestedAmount = r.RequestedAmount,
            ApprovedAmount = r.ApprovedAmount,
            ExpenseDate = r.ExpenseDate,
            CreatedAtUtc = r.CreatedAtUtc
        }).ToList();

        return TicketOperationResult<AdminReimbursementListResponseDto>.Success(new AdminReimbursementListResponseDto
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        });
    }

    /// <summary>
    /// Restricts reimbursements to a request status. The status comes from the ticket's most recent approval request,
    /// so a rejected request followed by a new request is reported by the new request.
    /// </summary>
    internal static IQueryable<ReimbursementDetail> ApplyRequestStatusFilter(
        HelpDeskDbContext dbContext,
        IQueryable<ReimbursementDetail> query,
        ReimbursementRequestStatus? status)
    {
        if (!status.HasValue)
        {
            return query;
        }

        var approvals = dbContext.Approvals;
        return status.Value switch
        {
            ReimbursementRequestStatus.NotRequested =>
                query.Where(r => !approvals.Any(a => a.TicketId == r.TicketId)),
            ReimbursementRequestStatus.Pending => WhereLatestApprovalIs(query, approvals, ApprovalStatus.Pending),
            ReimbursementRequestStatus.Approved => WhereLatestApprovalIs(query, approvals, ApprovalStatus.Approved),
            ReimbursementRequestStatus.Rejected => WhereLatestApprovalIs(query, approvals, ApprovalStatus.Rejected),
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown reimbursement status.")
        };
    }

    internal static ReimbursementRequestStatus ToRequestStatus(ApprovalStatus? latestApprovalStatus) =>
        latestApprovalStatus switch
        {
            ApprovalStatus.Pending => ReimbursementRequestStatus.Pending,
            ApprovalStatus.Approved => ReimbursementRequestStatus.Approved,
            ApprovalStatus.Rejected => ReimbursementRequestStatus.Rejected,
            _ => ReimbursementRequestStatus.NotRequested
        };

    private static IQueryable<ReimbursementDetail> WhereLatestApprovalIs(
        IQueryable<ReimbursementDetail> query,
        IQueryable<Approval> approvals,
        ApprovalStatus target) =>
        query.Where(r => approvals
            .Where(a => a.TicketId == r.TicketId)
            .OrderByDescending(a => a.RequestedAtUtc)
            .ThenByDescending(a => a.Id)
            .Take(1)
            .Any(a => a.ApprovalStatus == target));

    private async Task<ReimbursementDetailResponseDto?> LoadReimbursementDtoAsync(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        var dto = await _dbContext.ReimbursementDetails
            .AsNoTracking()
            .Where(r => r.TicketId == ticketId)
            .Select(ReimbursementProjection)
            .FirstOrDefaultAsync(cancellationToken);

        if (dto is null)
        {
            return null;
        }

        var threshold = await SystemSettingsService.GetEffectiveReimbursementThresholdAsync(
            _dbContext,
            cancellationToken);

        return new ReimbursementDetailResponseDto
        {
            Id = dto.Id,
            TicketId = dto.TicketId,
            TicketNumber = dto.TicketNumber,
            TicketTitle = dto.TicketTitle,
            TicketStatus = dto.TicketStatus,
            CategoryName = dto.CategoryName,
            SubCategoryName = dto.SubCategoryName,
            RequestedAmount = dto.RequestedAmount,
            ApprovedAmount = dto.ApprovedAmount,
            ApprovalThreshold = threshold,
            ExceedsApprovalThreshold = dto.RequestedAmount > threshold,
            ExpenseDescription = dto.ExpenseDescription,
            ExpenseDate = dto.ExpenseDate,
            CreatedAtUtc = dto.CreatedAtUtc,
            UpdatedAtUtc = dto.UpdatedAtUtc
        };
    }
}
