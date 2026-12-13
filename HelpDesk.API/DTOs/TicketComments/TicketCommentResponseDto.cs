namespace HelpDesk.API.DTOs.TicketComments;

/// <summary>
/// Safe representation of a ticket comment returned by comment endpoints.
/// </summary>
public sealed class TicketCommentResponseDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public Guid UserId { get; init; }

    public string AuthorName { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public bool IsInternal { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }
}
