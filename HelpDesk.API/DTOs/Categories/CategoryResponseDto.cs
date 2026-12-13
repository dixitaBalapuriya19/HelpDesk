namespace HelpDesk.API.DTOs.Categories;

/// <summary>
/// Safe category projection returned by catalog endpoints.
/// </summary>
public sealed class CategoryResponseDto
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public bool IsActive { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public IReadOnlyList<SubCategoryResponseDto> SubCategories { get; init; } = [];
}
