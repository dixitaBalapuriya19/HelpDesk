using System.Data;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Auth;
using HelpDesk.API.Models;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements user authentication, sessions, password changes and resets, and current-user profile retrieval.
/// </summary>
public sealed class AuthService : IAuthService
{
    private const string InvalidResetMessage = "This reset link is invalid or has expired. Request a new one.";
    private const string ResetNotCompletedMessage = "We could not complete the password reset. Request a new link and try again.";
    private const string PasswordNotChangedMessage = "Your password could not be changed. Try again.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ITokenService _tokenService;
    private readonly HelpDeskDbContext _dbContext;
    private readonly IPasswordResetMailer _passwordResetMailer;
    private readonly IAuditService? _auditService;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        ITokenService tokenService,
        HelpDeskDbContext dbContext,
        IPasswordResetMailer passwordResetMailer,
        ILogger<AuthService> logger,
        IAuditService? auditService = null)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenService = tokenService;
        _dbContext = dbContext;
        _passwordResetMailer = passwordResetMailer;
        _logger = logger;
        _auditService = auditService;
    }

    /// <inheritdoc />
    public async Task<AuthResponseDto?> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedEmail = email?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedEmail) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        var user = await _userManager.FindByEmailAsync(normalizedEmail);
        if (user is null)
        {
            return null;
        }

        if (!user.IsActive)
        {
            _logger.LogWarning("Rejected login attempt for inactive user {UserId}.", user.Id);
            return null;
        }

        var signInResult = await _signInManager.CheckPasswordSignInAsync(
            user,
            password,
            lockoutOnFailure: true);

        if (!signInResult.Succeeded)
        {
            if (signInResult.IsLockedOut)
            {
                _logger.LogWarning("Rejected login attempt for locked-out user {UserId}.", user.Id);
            }

            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();

        var roles = (await _userManager.GetRolesAsync(user)).ToList();
        return BuildAuthResponse(user, roles);
    }

    /// <inheritdoc />
    public async Task<CurrentUserDto?> GetCurrentUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty)
        {
            return null;
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();

        var roles = (await _userManager.GetRolesAsync(user)).ToList();
        return ToProfile(user, roles);
    }

    /// <inheritdoc />
    public async Task<bool> LogoutAsync(
        Guid userId,
        Guid tokenId,
        DateTimeOffset tokenExpiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty || tokenId == Guid.Empty)
        {
            return false;
        }

        var userExists = await _dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;

        // Only this session's token is revoked; the user's other sessions stay signed in.
        if (!await _dbContext.RevokedTokens.AnyAsync(t => t.TokenId == tokenId, cancellationToken))
        {
            _dbContext.RevokedTokens.Add(new RevokedToken
            {
                TokenId = tokenId,
                UserId = userId,
                ExpiresAtUtc = tokenExpiresAtUtc,
                RevokedAtUtc = now
            });

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Two logouts for the same token raced. If the other request has now revoked it, this logout
                // has still succeeded. Otherwise the failure is real and must surface.
                _dbContext.ChangeTracker.Clear();
                var revokedByOtherRequest = await _dbContext.RevokedTokens
                    .AsNoTracking()
                    .AnyAsync(t => t.TokenId == tokenId, cancellationToken);
                if (!revokedByOtherRequest)
                {
                    throw;
                }
            }
        }

        // Cleanup runs after the revocation is committed, so it can never undo or block this logout.
        await PurgeExpiredRevocationsAsync(now, cancellationToken);
        return true;
    }

    /// <summary>
    /// Deletes revocations whose tokens would have expired on their own. This is best-effort housekeeping:
    /// a failure is logged and retried on the next logout, and it never changes the logout result.
    /// </summary>
    private async Task PurgeExpiredRevocationsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            await _dbContext.RevokedTokens
                .Where(t => t.ExpiresAtUtc < now)
                .ExecuteDeleteAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Expired revoked-token cleanup failed; it will be retried on a later logout.");
        }
    }

    /// <inheritdoc />
    public async Task<PasswordOperationResult> ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty)
        {
            return new PasswordOperationResult(false, "Invalid authentication token.");
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            return new PasswordOperationResult(false, "The new password must be different from the current password.");
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive)
        {
            return new PasswordOperationResult(false, "Invalid authentication token.");
        }

        // Each Identity call saves on its own, so the password hash, the stamp rotation and the forced-change
        // flag are written in one transaction. If any step fails, nothing is kept.
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        try
        {
            var changeResult = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);
            if (!changeResult.Succeeded)
            {
                await RollbackAsync(transaction);
                var message = changeResult.Errors.Any(e => e.Code == "PasswordMismatch")
                    ? MapPasswordErrors(changeResult, treatMismatchAsCurrentPassword: true)
                    : MapPasswordRuleErrorsOr(changeResult, PasswordNotChangedMessage);
                return new PasswordOperationResult(false, message);
            }

            // Rotating the stamp signs out every existing session, including this one; a new token is issued below.
            var stampResult = await _userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                await RollbackAsync(transaction);
                return new PasswordOperationResult(false, PasswordNotChangedMessage);
            }

            // Cleared only after the password change has succeeded, so a failed change keeps the forced-change flag.
            user.MustChangePassword = false;
            var updateResult = await _userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                await RollbackAsync(transaction);
                return new PasswordOperationResult(false, PasswordNotChangedMessage);
            }

            _auditService?.Record("Auth", "PasswordChanged", user.Id.ToString(), user.Email, "Password changed by the user.");
            if (_auditService is not null)
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await RollbackAsync(transaction);
            return new PasswordOperationResult(false, PasswordNotChangedMessage);
        }
        catch (Exception)
        {
            await RollbackAsync(transaction);
            throw;
        }

        var roles = (await _userManager.GetRolesAsync(user)).ToList();
        return new PasswordOperationResult(true, null, BuildAuthResponse(user, roles));
    }

    /// <inheritdoc />
    public async Task ForgotPasswordAsync(string email, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedEmail = email?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return;
        }

        var user = await _userManager.FindByEmailAsync(normalizedEmail);
        if (user is null || !user.IsActive)
        {
            // Same outward result as a real account; nothing is sent.
            return;
        }

        var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
        _auditService?.Record("Auth", "PasswordResetRequested", user.Id.ToString(), user.Email, "Password reset requested.");
        if (_auditService is not null)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var displayName = $"{user.FirstName} {user.LastName}".Trim();
        await _passwordResetMailer.SendResetLinkAsync(
            user.Email ?? normalizedEmail,
            displayName.Length > 0 ? displayName : "Help Desk user",
            resetToken,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<PasswordOperationResult> ResetPasswordAsync(
        string email,
        string token,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedEmail = email?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedEmail) || string.IsNullOrWhiteSpace(token))
        {
            return new PasswordOperationResult(false, InvalidResetMessage);
        }

        var user = await _userManager.FindByEmailAsync(normalizedEmail);
        if (user is null || !user.IsActive)
        {
            return new PasswordOperationResult(false, InvalidResetMessage);
        }

        // The reset, the forced-change flag, the stamp rotation and the lockout reset are written in one
        // transaction. Each Identity call saves on its own, so a failure at any step must roll all of them back.
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        try
        {
            // Identity checks the token's signature, expiry and purpose, then sets the new password.
            // The stamp changes as part of this, so the same token cannot be used twice.
            var resetResult = await _userManager.ResetPasswordAsync(user, token, newPassword);
            if (!resetResult.Succeeded)
            {
                await RollbackAsync(transaction);
                return new PasswordOperationResult(
                    false,
                    IsTokenOrConcurrencyProblem(resetResult)
                        ? InvalidResetMessage
                        : MapPasswordRuleErrorsOr(resetResult, ResetNotCompletedMessage));
            }

            // Rotate the stamp explicitly, so existing sessions end regardless of Identity's internal behaviour.
            var stampResult = await _userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                await RollbackAsync(transaction);
                return new PasswordOperationResult(false, ResetNotCompletedMessage);
            }

            user.MustChangePassword = false;
            var updateResult = await _userManager.UpdateAsync(user);
            if (!updateResult.Succeeded)
            {
                await RollbackAsync(transaction);
                return new PasswordOperationResult(
                    false,
                    IsTokenOrConcurrencyProblem(updateResult) ? InvalidResetMessage : ResetNotCompletedMessage);
            }

            // A user locked out by repeated failed sign-ins can sign in again once the reset succeeds.
            var failedCountResult = await _userManager.ResetAccessFailedCountAsync(user);
            if (!failedCountResult.Succeeded)
            {
                await RollbackAsync(transaction);
                return new PasswordOperationResult(false, ResetNotCompletedMessage);
            }

            var lockoutResult = await _userManager.SetLockoutEndDateAsync(user, null);
            if (!lockoutResult.Succeeded)
            {
                await RollbackAsync(transaction);
                return new PasswordOperationResult(false, ResetNotCompletedMessage);
            }

            _auditService?.Record("Auth", "PasswordResetCompleted", user.Id.ToString(), user.Email, "Password reset completed.");
            if (_auditService is not null)
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await RollbackAsync(transaction);
            return new PasswordOperationResult(false, InvalidResetMessage);
        }
        catch (Exception)
        {
            await RollbackAsync(transaction);
            throw;
        }

        _logger.LogInformation("Password reset completed for user {UserId}.", user.Id);
        return new PasswordOperationResult(true, null);
    }

    private async Task RollbackAsync(IDbContextTransaction transaction)
    {
        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
        _dbContext.ChangeTracker.Clear();
    }

    /// <summary>
    /// A reused or superseded token shows up as InvalidToken, and a concurrent write as ConcurrencyFailure.
    /// Both must produce the same generic reset message, so the caller cannot tell them apart.
    /// </summary>
    private static bool IsTokenOrConcurrencyProblem(IdentityResult result) =>
        result.Errors.Any(e => e.Code is "InvalidToken" or "ConcurrencyFailure");

    private AuthResponseDto BuildAuthResponse(ApplicationUser user, IReadOnlyList<string> roles)
    {
        var (accessToken, expiresAtUtc) = _tokenService.GenerateAccessToken(user, roles);

        return new AuthResponseDto
        {
            AccessToken = accessToken,
            TokenType = "Bearer",
            ExpiresAtUtc = expiresAtUtc,
            User = ToProfile(user, roles),
            Roles = roles
        };
    }

    private static CurrentUserDto ToProfile(ApplicationUser user, IReadOnlyList<string> roles) => new()
    {
        UserId = user.Id,
        Email = user.Email ?? string.Empty,
        FirstName = user.FirstName,
        LastName = user.LastName,
        Roles = roles,
        MustChangePassword = user.MustChangePassword
    };

    /// <summary>
    /// Shows the password-rule messages (length, character classes, mismatch) to the user. Any other Identity
    /// error, such as one raised by a user validator or a store, is replaced by the generic fallback so raw
    /// internal text never reaches the client.
    /// </summary>
    private static string MapPasswordRuleErrorsOr(IdentityResult result, string fallback)
    {
        var allPasswordRules = result.Errors.Any() &&
                               result.Errors.All(e => e.Code.StartsWith("Password", StringComparison.Ordinal));
        return allPasswordRules ? MapPasswordErrors(result, treatMismatchAsCurrentPassword: false) : fallback;
    }

    private static string MapPasswordErrors(IdentityResult result, bool treatMismatchAsCurrentPassword)
    {
        if (treatMismatchAsCurrentPassword && result.Errors.Any(e => e.Code == "PasswordMismatch"))
        {
            return "Your current password is incorrect.";
        }

        // Identity's descriptions describe the password rules, so they are safe to show.
        return string.Join(" ", result.Errors.Select(e => e.Description));
    }
}
