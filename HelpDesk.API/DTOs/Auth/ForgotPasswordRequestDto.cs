using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Auth;

/// <summary>
/// Request payload for starting a password reset.
/// </summary>
public sealed class ForgotPasswordRequestDto
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;
}
