using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Tickets;

/// <summary>
/// Request payload for creating a new support ticket.
/// </summary>
public sealed class CreateTicketRequestDto : IValidatableObject
{
    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [Required]
    [MaxLength(4000)]
    public string Description { get; set; } = string.Empty;

    [Required]
    public Guid? SubCategoryId { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (SubCategoryId.HasValue && SubCategoryId.Value == Guid.Empty)
        {
            yield return new ValidationResult(
                "SubCategoryId must be a valid non-empty GUID.",
                [nameof(SubCategoryId)]);
        }
    }
}
