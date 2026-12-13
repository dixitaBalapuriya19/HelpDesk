using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Categories;

/// <summary>
/// Request payload for activating or deactivating a category or subcategory.
/// </summary>
public sealed class UpdateCatalogStatusRequestDto
{
    [Required]
    public bool? IsActive { get; set; }
}
