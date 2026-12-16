using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Dispatches post-commit transactional workflow emails using only safe metadata and isolated EmailLog persistence.
/// </summary>
public interface IEmailService
{
    /// <summary>
    /// Sends the ticket-created email to the requester and to active Admins.
    /// <paramref name="creatorUserId"/> identifies the account that performed the creation (for example an
    /// Admin creating on behalf of an employee); it is excluded from the Admin broadcast so it does not
    /// receive a notification for its own action.
    /// </summary>
    Task SendTicketCreatedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        Guid? requesterUserId,
        CancellationToken cancellationToken = default,
        Guid? creatorUserId = null);

    Task SendTicketAssignedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        bool isReassignment,
        CancellationToken cancellationToken = default);

    Task SendTicketUnassignedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default);

    Task SendTicketStatusChangedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        TicketStatus newStatus,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default);

    Task SendPublicCommentAddedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default);

    Task SendApprovalRequestedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        Guid? excludedActorUserId,
        Guid requesterId,
        CancellationToken cancellationToken = default);

    Task SendApprovalDecisionEmailAsync(
        Guid ticketId,
        string ticketNumber,
        bool approved,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default);

    Task SendAccountCreatedEmailAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default);

    Task SendUserRolesChangedEmailAsync(
        Guid targetUserId,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default);

    Task SendAccountStatusChangedEmailAsync(
        Guid targetUserId,
        bool isActivated,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default);
}
