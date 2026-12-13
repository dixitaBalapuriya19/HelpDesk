using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Categories;

/// <summary>
/// Request payload for updating a category's name and description.
/// </summary>
public sealed class UpdateCategoryRequestDto : IValidatableObject
{
    [Required]
    [MaxLength(CategoryService.MaxNameLength)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(CategoryService.MaxDescriptionLength)]
    public string? Description { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        CategoryService.ValidateNameAndDescription(Name, Description);
}
