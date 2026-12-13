using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Categories;

/// <summary>
/// Request payload for creating a subcategory under an active parent category.
/// </summary>
public sealed class CreateSubCategoryRequestDto : IValidatableObject
{
    [Required]
    public Guid? CategoryId { get; set; }

    [Required]
    [MaxLength(CategoryService.MaxNameLength)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(CategoryService.MaxDescriptionLength)]
    public string? Description { get; set; }

    [Required]
    public TicketPriority? DefaultPriority { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!CategoryId.HasValue || CategoryId.Value == Guid.Empty)
        {
            yield return new ValidationResult(
                "A valid CategoryId is required.",
                ["CategoryId"]);
        }

        foreach (var err in CategoryService.ValidateNameAndDescription(Name, Description))
        {
            yield return err;
        }

        if (!DefaultPriority.HasValue || !Enum.IsDefined(DefaultPriority.Value))
        {
            yield return new ValidationResult(
                "A valid DefaultPriority (Low, Medium, High, Critical) is required.",
                ["DefaultPriority"]);
        }
    }
}
