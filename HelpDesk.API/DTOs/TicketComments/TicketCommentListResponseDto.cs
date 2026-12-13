namespace HelpDesk.API.DTOs.TicketComments;

/// <summary>
/// Paginated response containing visible ticket comments and pagination metadata.
/// </summary>
public sealed class TicketCommentListResponseDto
{
    public IReadOnlyList<TicketCommentResponseDto> Items { get; init; } = [];

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int TotalCount { get; init; }

    public int TotalPages { get; init; }
}
