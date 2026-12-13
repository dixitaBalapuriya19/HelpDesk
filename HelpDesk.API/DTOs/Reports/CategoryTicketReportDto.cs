namespace HelpDesk.API.DTOs.Reports;

public sealed class SubCategoryTicketCountDto
{
    public Guid SubCategoryId { get; init; }

    public string SubCategoryName { get; init; } = string.Empty;

    public bool IsActive { get; init; }

    public int TicketCount { get; init; }
}

public sealed class CategoryTicketCountGroupDto
{
    public Guid CategoryId { get; init; }

    public string CategoryName { get; init; } = string.Empty;

    public bool IsActive { get; init; }

    public int TotalTickets { get; init; }

    public IReadOnlyList<SubCategoryTicketCountDto> SubCategories { get; init; } = [];
}

/// <summary>
/// Aggregated ticket counts grouped by category and subcategory.
/// </summary>
public sealed class CategoryTicketReportDto
{
    public DateTimeOffset? FromUtc { get; init; }

    public DateTimeOffset? ToUtc { get; init; }

    public IReadOnlyList<CategoryTicketCountGroupDto> Categories { get; init; } = [];
}
