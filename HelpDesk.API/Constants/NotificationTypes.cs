namespace HelpDesk.API.Constants;

/// <summary>
/// Defines canonical in-app notification type identifiers (within the 50-character database limit).
/// </summary>
public static class NotificationTypes
{
    public const string TicketCreated = "TicketCreated";
    public const string TicketAssigned = "TicketAssigned";
    public const string TicketUnassigned = "TicketUnassigned";
    public const string TicketStatusChanged = "TicketStatusChanged";
    public const string TicketPriorityChanged = "TicketPriorityChanged";
    public const string CommentAdded = "CommentAdded";
    public const string InternalCommentAdded = "InternalCommentAdded";
    public const string ApprovalRequested = "ApprovalRequested";
    public const string ApprovalApproved = "ApprovalApproved";
    public const string ApprovalRejected = "ApprovalRejected";
    public const string ReimbursementCreated = "ReimbursementCreated";
    public const string ReimbursementUpdated = "ReimbursementUpdated";
    public const string UserRolesChanged = "UserRolesChanged";
    public const string AccountActivated = "AccountActivated";
    public const string AccountDeactivated = "AccountDeactivated";
    public const string TicketAttentionReminder = "TicketAttentionReminder";
    public const string ApprovalReminder = "ApprovalReminder";
}
