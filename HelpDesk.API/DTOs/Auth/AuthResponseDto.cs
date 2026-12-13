namespace HelpDesk.API.DTOs.Auth;

/// <summary>
/// Represents the authentication response returned after a successful sign-in.
/// </summary>
public sealed class AuthResponseDto
{
    public string AccessToken { get; init; } = string.Empty;

    public string TokenType { get; init; } = "Bearer";

    public DateTimeOffset ExpiresAtUtc { get; init; }

    public CurrentUserDto User { get; init; } = new();

    public IReadOnlyList<string> Roles { get; init; } = [];
}
