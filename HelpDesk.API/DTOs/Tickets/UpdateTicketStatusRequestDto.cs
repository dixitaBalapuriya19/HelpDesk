using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Tickets;

/// <summary>
/// Request payload for transitioning a ticket to a new workflow status.
/// </summary>
public sealed class UpdateTicketStatusRequestDto : IValidatableObject
{
    [Required]
    public TicketStatus? NewStatus { get; set; }

    [MaxLength(500)]
    public string? Remarks { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NewStatus.HasValue && !Enum.IsDefined(NewStatus.Value))
        {
            yield return new ValidationResult(
                "NewStatus must be a valid ticket status.",
                [nameof(NewStatus)]);
        }
    }
}
