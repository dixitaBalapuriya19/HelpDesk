using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Assignments;

/// <summary>
/// Request payload for mapping an assignee to a ticket subcategory.
/// </summary>
public sealed class CreateAssigneeMappingRequestDto : IValidatableObject
{
    [Required]
    public Guid? AssigneeId { get; set; }

    [Required]
    public Guid? SubCategoryId { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AssigneeId.HasValue && AssigneeId.Value == Guid.Empty)
        {
            yield return new ValidationResult(
                "AssigneeId must be a valid non-empty GUID.",
                [nameof(AssigneeId)]);
        }

        if (SubCategoryId.HasValue && SubCategoryId.Value == Guid.Empty)
        {
            yield return new ValidationResult(
                "SubCategoryId must be a valid non-empty GUID.",
                [nameof(SubCategoryId)]);
        }
    }
}
