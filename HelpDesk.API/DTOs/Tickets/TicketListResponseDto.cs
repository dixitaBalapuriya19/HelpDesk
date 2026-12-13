namespace HelpDesk.API.DTOs.Tickets;

/// <summary>
/// Paginated response containing visible helpdesk tickets and pagination metadata.
/// </summary>
public sealed class TicketListResponseDto
{
    public IReadOnlyList<TicketResponseDto> Items { get; init; } = [];

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int TotalCount { get; init; }

    public int TotalPages { get; init; }
}
