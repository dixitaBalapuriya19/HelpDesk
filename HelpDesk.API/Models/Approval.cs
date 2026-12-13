using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents an approval request and decision record for a helpdesk ticket.
/// </summary>
public class Approval
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public Guid RequestedByUserId { get; set; }

    public Guid? DecidedByUserId { get; set; }

    public ApprovalStatus ApprovalStatus { get; set; }

    public string? ApprovalRemarks { get; set; }

    public DateTimeOffset RequestedAtUtc { get; set; }

    public DateTimeOffset? DecidedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public ApplicationUser RequestedByUser { get; set; } = null!;

    public ApplicationUser? DecidedByUser { get; set; }
}
