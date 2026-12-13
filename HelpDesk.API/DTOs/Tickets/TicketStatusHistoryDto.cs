using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Tickets;

/// <summary>
/// Safe representation of a ticket status transition history record.
/// </summary>
public sealed class TicketStatusHistoryDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public TicketStatus? OldStatus { get; init; }

    public TicketStatus NewStatus { get; init; }

    public Guid ChangedByUserId { get; init; }

    public string ChangedByName { get; init; } = string.Empty;

    public string? Remarks { get; init; }

    public DateTimeOffset ChangedAtUtc { get; init; }
}
