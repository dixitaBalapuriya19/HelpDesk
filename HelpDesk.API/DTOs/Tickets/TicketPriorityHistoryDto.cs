using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Tickets;

/// <summary>
/// Safe representation of a ticket priority change history record.
/// </summary>
public sealed class TicketPriorityHistoryDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public TicketPriority? OldPriority { get; init; }

    public TicketPriority NewPriority { get; init; }

    public Guid ChangedByUserId { get; init; }

    public string ChangedByName { get; init; } = string.Empty;

    public string? Reason { get; init; }

    public DateTimeOffset ChangedAtUtc { get; init; }
}
