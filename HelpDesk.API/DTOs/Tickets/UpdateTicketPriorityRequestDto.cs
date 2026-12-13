using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Tickets;

/// <summary>
/// Request payload for updating a ticket's priority level.
/// </summary>
public sealed class UpdateTicketPriorityRequestDto : IValidatableObject
{
    [Required]
    public TicketPriority? NewPriority { get; set; }

    [Required(AllowEmptyStrings = false, ErrorMessage = "A non-empty reason is required when changing ticket priority.")]
    [MaxLength(TicketPriorityService.MaxReasonLength)]
    public string? Reason { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NewPriority.HasValue && !Enum.IsDefined(NewPriority.Value))
        {
            yield return new ValidationResult(
                "NewPriority must be a valid ticket priority.",
                [nameof(NewPriority)]);
        }

        if (!TicketPriorityService.TryNormalizeReason(Reason, out _, out var reasonError))
        {
            yield return new ValidationResult(
                reasonError!,
                [nameof(Reason)]);
        }
    }
}
