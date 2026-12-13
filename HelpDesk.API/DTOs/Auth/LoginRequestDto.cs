using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Auth;

/// <summary>
/// Request payload for authenticating an existing user by email and password.
/// </summary>
public sealed class LoginRequestDto
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required]
    public string Password { get; set; } = string.Empty;
}
