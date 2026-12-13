using System.Linq.Expressions;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Notifications;
using HelpDesk.API.Models;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements strictly owner-scoped in-app notification retrieval, unread counting, read updates,
/// and transaction-participating notification staging.
/// </summary>
public sealed class NotificationService : INotificationService
{
    private const int MaxTitleLength = 200;
    private const int MaxMessageLength = 2000;
    private const int MaxNotificationTypeLength = 50;
    private static readonly Expression<Func<Notification, NotificationResponseDto>> NotificationProjection =
        n => new NotificationResponseDto
        {
            Id = n.Id,
            TicketId = n.TicketId,
            Title = n.Title,
            Message = n.Message,
            NotificationType = n.NotificationType,
            IsRead = n.IsRead,
            CreatedAtUtc = n.CreatedAtUtc,
            ReadAtUtc = n.ReadAtUtc
        };

    private readonly HelpDeskDbContext _dbContext;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        HelpDeskDbContext dbContext,
        ILogger<NotificationService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<NotificationListResponseDto>> GetNotificationsAsync(
        Guid currentUserId,
        NotificationQueryParametersDto queryParameters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queryParameters);
        cancellationToken.ThrowIfCancellationRequested();

        if (queryParameters.Page < 1)
        {
            return TicketOperationResult<NotificationListResponseDto>.BadRequest("Page must be at least 1.");
        }

        if (queryParameters.PageSize < 1)
        {
            return TicketOperationResult<NotificationListResponseDto>.BadRequest("PageSize must be at least 1.");
        }

        var accessError = await ValidateActiveUserAsync<NotificationListResponseDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var page = queryParameters.Page;
        var pageSize = Math.Min(queryParameters.PageSize, NotificationQueryParametersDto.MaxPageSize);

        var query = _dbContext.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == currentUserId);

        if (queryParameters.IsRead.HasValue)
        {
            var isRead = queryParameters.IsRead.Value;
            query = query.Where(n => n.IsRead == isRead);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)pageSize);

        var skip = (long)(page - 1) * pageSize;

        IReadOnlyList<NotificationResponseDto> items = totalCount == 0 || skip >= totalCount
            ? []
            : await query
                .OrderByDescending(n => n.CreatedAtUtc)
                .ThenByDescending(n => n.Id)
                .Skip((int)skip)
                .Take(pageSize)
                .Select(NotificationProjection)
                .ToListAsync(cancellationToken);

        return TicketOperationResult<NotificationListResponseDto>.Success(new NotificationListResponseDto
        {
            Items = items,
            TotalCount = totalCount,
            PageNumber = page,
            PageSize = pageSize,
            TotalPages = totalPages
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<UnreadNotificationCountDto>> GetUnreadCountAsync(
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessError = await ValidateActiveUserAsync<UnreadNotificationCountDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var unreadCount = await _dbContext.Notifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == currentUserId && !n.IsRead, cancellationToken);

        return TicketOperationResult<UnreadNotificationCountDto>.Success(new UnreadNotificationCountDto
        {
            UnreadCount = unreadCount
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<NotificationResponseDto>> MarkAsReadAsync(
        Guid notificationId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessError = await ValidateActiveUserAsync<NotificationResponseDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        if (notificationId == Guid.Empty)
        {
            return TicketOperationResult<NotificationResponseDto>.NotFound("Notification was not found.");
        }

        var now = DateTimeOffset.UtcNow;

        // Atomic conditional update prevents concurrent requests from overwriting ReadAtUtc.
        var updatedCount = await _dbContext.Notifications
            .Where(n => n.Id == notificationId && n.UserId == currentUserId && !n.IsRead)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(n => n.IsRead, true)
                    .SetProperty(n => n.ReadAtUtc, now),
                cancellationToken);

        var notification = await _dbContext.Notifications
            .AsNoTracking()
            .Where(n => n.Id == notificationId && n.UserId == currentUserId)
            .Select(NotificationProjection)
            .FirstOrDefaultAsync(cancellationToken);

        if (notification is null)
        {
            return TicketOperationResult<NotificationResponseDto>.NotFound("Notification was not found.");
        }

        if (updatedCount > 0)
        {
            _logger.LogInformation(
                "Marked notification {NotificationId} as read for user {UserId}.",
                notificationId,
                currentUserId);
        }

        return TicketOperationResult<NotificationResponseDto>.Success(notification);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<MarkAllNotificationsReadResponseDto>> MarkAllAsReadAsync(
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessError = await ValidateActiveUserAsync<MarkAllNotificationsReadResponseDto>(
            currentUserId,
            cancellationToken);

        if (accessError is not null)
        {
            return accessError;
        }

        var now = DateTimeOffset.UtcNow;

        var updatedCount = await _dbContext.Notifications
            .Where(n => n.UserId == currentUserId && !n.IsRead)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(n => n.IsRead, true)
                    .SetProperty(n => n.ReadAtUtc, now),
                cancellationToken);

        _logger.LogInformation(
            "Marked {UpdatedCount} unread notification(s) as read for user {UserId}.",
            updatedCount,
            currentUserId);

        return TicketOperationResult<MarkAllNotificationsReadResponseDto>.Success(
            new MarkAllNotificationsReadResponseDto
            {
                UpdatedCount = updatedCount
            });
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Notification>> StageTicketNotificationsAsync(
        Guid ticketId,
        IReadOnlyCollection<Guid> candidateUserIds,
        bool includeActiveAdmins,
        Guid excludedActorUserId,
        string title,
        string message,
        string notificationType,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default) =>
        StageTicketNotificationsAsync(
            ticketId,
            candidateUserIds,
            includeActiveAdmins,
            [excludedActorUserId],
            title,
            message,
            notificationType,
            createdAtUtc,
            cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Notification>> StageTicketNotificationsAsync(
        Guid ticketId,
        IReadOnlyCollection<Guid> candidateUserIds,
        bool includeActiveAdmins,
        IReadOnlyCollection<Guid> excludedUserIds,
        string title,
        string message,
        string notificationType,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidateUserIds);
        ArgumentNullException.ThrowIfNull(excludedUserIds);
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty)
        {
            throw new ArgumentException("A valid TicketId is required.", nameof(ticketId));
        }

        return await StageNotificationsCoreAsync(
            ticketId,
            candidateUserIds,
            includeActiveAdmins,
            excludedUserIds,
            title,
            message,
            notificationType,
            createdAtUtc,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Notification?> StageUserNotificationAsync(
        Guid targetUserId,
        Guid excludedActorUserId,
        string title,
        string message,
        string notificationType,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyCollection<Guid> candidateUserIds = targetUserId != Guid.Empty
            ? [targetUserId]
            : [];
        IReadOnlyCollection<Guid> excludedUserIds = excludedActorUserId != Guid.Empty
            ? [excludedActorUserId]
            : [];

        var staged = await StageNotificationsCoreAsync(
            ticketId: null,
            candidateUserIds,
            includeActiveAdmins: false,
            excludedUserIds,
            title,
            message,
            notificationType,
            createdAtUtc,
            cancellationToken);

        return staged.Count > 0 ? staged[0] : null;
    }

    private async Task<IReadOnlyList<Notification>> StageNotificationsCoreAsync(
        Guid? ticketId,
        IReadOnlyCollection<Guid> candidateUserIds,
        bool includeActiveAdmins,
        IReadOnlyCollection<Guid> excludedUserIds,
        string title,
        string message,
        string notificationType,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        var normalizedTitle = NormalizeRequiredField(title, MaxTitleLength, nameof(title));
        var normalizedMessage = NormalizeRequiredField(message, MaxMessageLength, nameof(message));
        var normalizedType = NormalizeRequiredField(notificationType, MaxNotificationTypeLength, nameof(notificationType));

        var excludedSet = new HashSet<Guid>(excludedUserIds.Where(id => id != Guid.Empty));
        var excludedList = excludedSet.ToList();

        var filteredCandidateIds = candidateUserIds
            .Where(id => id != Guid.Empty && !excludedSet.Contains(id))
            .Distinct()
            .ToList();

        var recipientIds = new HashSet<Guid>();

        if (filteredCandidateIds.Count > 0)
        {
            var activeCandidateIds = await _dbContext.Users
                .AsNoTracking()
                .Where(u => filteredCandidateIds.Contains(u.Id) && u.IsActive)
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);

            foreach (var candidateId in activeCandidateIds)
            {
                recipientIds.Add(candidateId);
            }
        }

        if (includeActiveAdmins)
        {
            var normalizedAdminRole = AppRoles.Admin.ToUpperInvariant();
            var activeAdminQuery =
                from u in _dbContext.Users.AsNoTracking()
                join ur in _dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
                join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
                where u.IsActive && r.NormalizedName == normalizedAdminRole
                select u.Id;

            if (excludedList.Count > 0)
            {
                activeAdminQuery = activeAdminQuery.Where(id => !excludedList.Contains(id));
            }

            var activeAdminIds = await activeAdminQuery
                .Distinct()
                .ToListAsync(cancellationToken);

            foreach (var adminId in activeAdminIds)
            {
                recipientIds.Add(adminId);
            }
        }

        if (recipientIds.Count == 0)
        {
            return [];
        }

        var stagedNotifications = new List<Notification>(recipientIds.Count);
        foreach (var recipientId in recipientIds)
        {
            var notification = new Notification
            {
                Id = Guid.NewGuid(),
                UserId = recipientId,
                TicketId = ticketId,
                Title = normalizedTitle,
                Message = normalizedMessage,
                NotificationType = normalizedType,
                IsRead = false,
                CreatedAtUtc = createdAtUtc,
                ReadAtUtc = null
            };

            _dbContext.Notifications.Add(notification);
            stagedNotifications.Add(notification);
        }

        return stagedNotifications;
    }

    private async Task<TicketOperationResult<T>?> ValidateActiveUserAsync<T>(
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<T>.Forbidden("Authenticated user identifier is invalid.");
        }

        var isActive = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == currentUserId)
            .Select(u => (bool?)u.IsActive)
            .FirstOrDefaultAsync(cancellationToken);

        if (isActive != true)
        {
            return TicketOperationResult<T>.Forbidden("User account is inactive or does not exist.");
        }

        return null;
    }

    private static string NormalizeRequiredField(string value, int maxLength, string paramName)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException($"{paramName} must not be empty.", paramName);
        }

        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
