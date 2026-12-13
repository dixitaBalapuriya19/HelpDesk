using HelpDesk.API.DTOs.Notifications;
using HelpDesk.API.Models;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines authenticated-user in-app notification retrieval, read-state updates, and transactional staging.
/// </summary>
public interface INotificationService
{
    Task<TicketOperationResult<NotificationListResponseDto>> GetNotificationsAsync(
        Guid currentUserId,
        NotificationQueryParametersDto queryParameters,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<UnreadNotificationCountDto>> GetUnreadCountAsync(
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<NotificationResponseDto>> MarkAsReadAsync(
        Guid notificationId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<MarkAllNotificationsReadResponseDto>> MarkAllAsReadAsync(
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Notification>> StageTicketNotificationsAsync(
        Guid ticketId,
        IReadOnlyCollection<Guid> candidateUserIds,
        bool includeActiveAdmins,
        Guid excludedActorUserId,
        string title,
        string message,
        string notificationType,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Notification>> StageTicketNotificationsAsync(
        Guid ticketId,
        IReadOnlyCollection<Guid> candidateUserIds,
        bool includeActiveAdmins,
        IReadOnlyCollection<Guid> excludedUserIds,
        string title,
        string message,
        string notificationType,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default);

    Task<Notification?> StageUserNotificationAsync(
        Guid targetUserId,
        Guid excludedActorUserId,
        string title,
        string message,
        string notificationType,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default);
}
