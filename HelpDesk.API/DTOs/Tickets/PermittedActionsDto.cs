using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Tickets;

/// <summary>
/// What the signed-in user may do on a ticket right now. A guide for the screens only: every write
/// operation checks the same rules again.
/// </summary>
public sealed class PermittedActionsDto
{
    /// <summary>Statuses staff may choose. Empty for someone who is only the requester.</summary>
    public IReadOnlyList<TicketStatus> AllowedStatuses { get; init; } = [];

    public string? StatusBlocker { get; init; }

    /// <summary>A requester may reopen their resolved ticket.</summary>
    public bool CanReopen { get; init; }

    public bool CanCreateReimbursement { get; init; }

    public string? ReimbursementBlocker { get; init; }

    public bool CanRequestApproval { get; init; }

    public string? RequestApprovalBlocker { get; init; }

    /// <summary>Whether the user sees staff-only content on this ticket and may write internal notes.</summary>
    public bool CanAccessInternalNotes { get; init; }
}
