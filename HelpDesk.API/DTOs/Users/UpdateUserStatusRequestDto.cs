using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Users;

/// <summary>
/// Request payload for activating or deactivating an employee account.
/// </summary>
public sealed class UpdateUserStatusRequestDto
{
    [Required]
    public bool? IsActive { get; set; }
}
