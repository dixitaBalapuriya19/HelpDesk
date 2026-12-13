using HelpDesk.API.DTOs.Auth;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines authentication and current-user profile operations.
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
    /// Rotates the user's security stamp so existing stateless JWT tokens are rejected immediately.
    /// </summary>
    Task<bool> LogoutAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
