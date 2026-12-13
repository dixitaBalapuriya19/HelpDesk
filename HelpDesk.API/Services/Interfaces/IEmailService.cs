using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Dispatches post-commit transactional workflow emails using only safe metadata and isolated EmailLog persistence.
/// </summary>
public interface IEmailService
{
    Task SendTicketCreatedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        Guid? requesterUserId,
        CancellationToken cancellationToken = default);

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
