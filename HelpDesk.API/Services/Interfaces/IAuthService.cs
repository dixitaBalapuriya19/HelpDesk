using HelpDesk.API.DTOs.Auth;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines authentication, session, and password operations.
/// </summary>
public interface IAuthService
{
    /// <summary>
    /// Authenticates a user by email and password and issues a JWT access token when valid.
    /// </summary>
    Task<AuthResponseDto?> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the authenticated user's profile and active roles.
    /// </summary>
    Task<CurrentUserDto?> GetCurrentUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Ends one session: records the current token's jti as revoked. The user's other sessions stay valid.
    /// </summary>
    Task<bool> LogoutAsync(
        Guid userId,
        Guid tokenId,
        DateTimeOffset tokenExpiresAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the signed-in user's password. Signs out all other sessions and returns a fresh token for this one.
    /// </summary>
    Task<PasswordOperationResult> ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts a password reset. Always completes the same way, whether or not the email belongs to an account,
    /// so callers cannot use it to discover accounts.
    /// </summary>
    Task ForgotPasswordAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Completes a password reset with a single-use token from the reset email.
    /// </summary>
    Task<PasswordOperationResult> ResetPasswordAsync(
        string email,
        string token,
        string newPassword,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Outcome of a password operation. On success for a change, <see cref="Auth"/> carries a new token.
/// </summary>
public sealed record PasswordOperationResult(bool Succeeded, string? Error, AuthResponseDto? Auth = null);
