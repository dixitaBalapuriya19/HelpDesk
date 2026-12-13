namespace HelpDesk.API.Models.Enums;

/// <summary>
/// Represents the lifecycle status of a helpdesk ticket.
/// </summary>
public enum TicketStatus
{
    New = 1,
    InProgress = 2,
    Blocked = 3,
    WaitingForApproval = 4,
    Resolved = 5,
    Reopened = 6
}
