using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Ai;

/// <summary>
/// Request payload to accept or reject an AI priority recommendation.
/// </summary>
public sealed class ReviewAiPriorityRecommendationRequestDto : IValidatableObject
{
    [Required]
    public bool? Accept { get; set; }

    [MaxLength(TicketPriorityService.MaxReasonLength)]
    public string? Reason { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Accept == true && !TicketPriorityService.TryNormalizeReason(Reason, out _, out var reasonError))
        {
            yield return new ValidationResult(
                reasonError!,
                [nameof(Reason)]);
        }
    }
}
