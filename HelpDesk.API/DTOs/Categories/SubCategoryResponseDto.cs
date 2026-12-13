using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Categories;

/// <summary>
/// Safe subcategory projection returned by catalog endpoints.
/// </summary>
public sealed class SubCategoryResponseDto
{
    public Guid Id { get; init; }

    public Guid CategoryId { get; init; }

    public string CategoryName { get; init; } = string.Empty;

    public bool CategoryIsActive { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public TicketPriority DefaultPriority { get; init; }

    public bool IsActive { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }
}
