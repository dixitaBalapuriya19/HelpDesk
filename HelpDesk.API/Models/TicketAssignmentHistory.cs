using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents an audit entry recording a change to a ticket's assignee.
/// </summary>
public class TicketAssignmentHistory
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public Guid? PreviousAssigneeId { get; set; }

    public Guid? NewAssigneeId { get; set; }

    public Guid? AssignedByUserId { get; set; }

    public AssignmentSource AssignmentSource { get; set; }

    public string? AssignmentReason { get; set; }

    public DateTimeOffset AssignedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public ApplicationUser? PreviousAssignee { get; set; }

    public ApplicationUser? NewAssignee { get; set; }

    public ApplicationUser? AssignedByUser { get; set; }
}
