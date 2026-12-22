using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Auth;

/// <summary>
/// Request payload for a signed-in user changing their own password.
/// </summary>
public sealed class ChangePasswordRequestDto
{
    [Required]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required]
    [MaxLength(128)]
    public string NewPassword { get; set; } = string.Empty;
}
