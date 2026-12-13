using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents an audit entry recording a change to a ticket's priority.
/// </summary>
public class TicketPriorityHistory
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public TicketPriority? OldPriority { get; set; }

    public TicketPriority NewPriority { get; set; }

    public Guid ChangedByUserId { get; set; }

    public string? Reason { get; set; }

    public DateTimeOffset ChangedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public ApplicationUser ChangedByUser { get; set; } = null!;
}
