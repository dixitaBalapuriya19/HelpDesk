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

    /// <summary>
    /// Optional employee (ticket requester) to create the ticket for. Honoured only when the
    /// authenticated caller is an Admin; omit it to create the ticket for yourself.
    /// </summary>
    public Guid? RequesterUserId { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (SubCategoryId.HasValue && SubCategoryId.Value == Guid.Empty)
        {
            yield return new ValidationResult(
                "SubCategoryId must be a valid non-empty GUID.",
                [nameof(SubCategoryId)]);
        }

        if (RequesterUserId.HasValue && RequesterUserId.Value == Guid.Empty)
        {
            yield return new ValidationResult(
                "RequesterUserId must be a valid non-empty GUID when provided.",
                [nameof(RequesterUserId)]);
        }
    }
}
