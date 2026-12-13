using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Assignments;

/// <summary>
/// Request payload for manually assigning a ticket to an eligible assignee.
/// </summary>
public sealed class ManualAssignTicketRequestDto : IValidatableObject
{
    [Required]
    public Guid? AssigneeId { get; set; }

    [MaxLength(500)]
    public string? AssignmentReason { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AssigneeId.HasValue && AssigneeId.Value == Guid.Empty)
        {
            yield return new ValidationResult(
                "AssigneeId must be a valid non-empty GUID.",
                [nameof(AssigneeId)]);
        }
    }
}
