namespace HelpDesk.API.DTOs.Notifications;

/// <summary>
/// Safe in-app notification projection returned to the owning user.
/// </summary>
public sealed class NotificationResponseDto
{
    public Guid Id { get; init; }

    public Guid? TicketId { get; init; }

    public string Title { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public string NotificationType { get; init; } = string.Empty;

    public bool IsRead { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTimeOffset? ReadAtUtc { get; init; }
}
