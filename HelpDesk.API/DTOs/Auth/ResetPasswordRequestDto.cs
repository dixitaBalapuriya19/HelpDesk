using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Auth;

/// <summary>
/// Request payload for completing a password reset with the token from the reset email.
/// </summary>
public sealed class ResetPasswordRequestDto
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(4096)]
    public string Token { get; set; } = string.Empty;

    [Required]
    [MaxLength(128)]
    public string NewPassword { get; set; } = string.Empty;
}
