using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Categories;

/// <summary>
/// Request payload for creating a new ticket category.
/// </summary>
public sealed class CreateCategoryRequestDto : IValidatableObject
{
    [Required]
    [MaxLength(CategoryService.MaxNameLength)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(CategoryService.MaxDescriptionLength)]
    public string? Description { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        CategoryService.ValidateNameAndDescription(Name, Description);
}
