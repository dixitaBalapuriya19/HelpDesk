using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Users;

/// <summary>
/// Request payload for replacing an employee's assigned application roles.
/// </summary>
public sealed class UpdateUserRolesRequestDto
{
    [Required]
    [ValidRoles]
    public List<string> Roles { get; set; } = [];
}
