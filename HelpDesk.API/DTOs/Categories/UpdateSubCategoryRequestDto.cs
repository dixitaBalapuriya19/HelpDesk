using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Categories;

/// <summary>
/// Request payload for updating a subcategory's name, description, and default priority.
/// </summary>
public sealed class UpdateSubCategoryRequestDto : IValidatableObject
{
    [Required]
    [MaxLength(CategoryService.MaxNameLength)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(CategoryService.MaxDescriptionLength)]
    public string? Description { get; set; }

    [Required]
    public TicketPriority? DefaultPriority { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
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
