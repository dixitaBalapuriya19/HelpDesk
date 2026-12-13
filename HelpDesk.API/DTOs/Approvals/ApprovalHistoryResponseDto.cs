namespace HelpDesk.API.DTOs.Approvals;

/// <summary>
/// Paginated response containing approval records and pagination metadata.
/// </summary>
public sealed class ApprovalHistoryResponseDto
{
    public IReadOnlyList<ApprovalResponseDto> Items { get; init; } = [];

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int TotalCount { get; init; }

    public int TotalPages { get; init; }
}
