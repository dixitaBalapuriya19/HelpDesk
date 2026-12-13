using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Assignments;

/// <summary>
/// Request payload for updating an assignee's availability status.
/// </summary>
public sealed class UpdateAssigneeAvailabilityRequestDto
{
    [Required]
    public bool? IsAvailable { get; set; }
}
