using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents a top-level ticket category.
/// </summary>
public class Category
{
    public Guid Id { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public ICollection<SubCategory> SubCategories { get; set; } = new List<SubCategory>();
}
