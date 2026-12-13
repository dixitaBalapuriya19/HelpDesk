namespace HelpDesk.API.DTOs.Auth;

/// <summary>
/// Represents the authenticated user's public profile and assigned roles.
/// </summary>
public sealed class CurrentUserDto
{
    public Guid UserId { get; init; }

    public string Email { get; init; } = string.Empty;

    public string FirstName { get; init; } = string.Empty;

    public string LastName { get; init; } = string.Empty;

    public IReadOnlyList<string> Roles { get; init; } = [];
}
