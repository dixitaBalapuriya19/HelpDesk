using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents a subcategory belonging to a parent ticket category.
/// </summary>
public class SubCategory
{
    public Guid Id { get; set; }

    public Guid CategoryId { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public TicketPriority DefaultPriority { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public Category Category { get; set; } = null!;
}
