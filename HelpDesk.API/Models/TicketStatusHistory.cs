using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents an audit entry recording a change to a ticket's status.
/// </summary>
public class TicketStatusHistory
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public TicketStatus? OldStatus { get; set; }

    public TicketStatus NewStatus { get; set; }

    public Guid ChangedByUserId { get; set; }

    public string? Remarks { get; set; }

    public DateTimeOffset ChangedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public ApplicationUser ChangedByUser { get; set; } = null!;
}
