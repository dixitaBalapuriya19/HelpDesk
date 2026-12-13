using HelpDesk.API.Models;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Generates signed JWT access tokens for authenticated users.
/// </summary>
public interface ITokenService
{
    /// <summary>
    /// Creates a signed JWT access token and its UTC expiration timestamp for the specified user and roles.
    /// </summary>
    (string AccessToken, DateTimeOffset ExpiresAtUtc) GenerateAccessToken(
        ApplicationUser user,
        IEnumerable<string> roles);
}
