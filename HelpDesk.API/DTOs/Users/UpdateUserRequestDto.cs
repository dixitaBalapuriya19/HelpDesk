using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Users;

/// <summary>
/// Request payload for updating an employee's basic profile details.
/// </summary>
public sealed class UpdateUserRequestDto
{
    [Required]
    [MaxLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string LastName { get; set; } = string.Empty;
}
