namespace HelpDesk.API.DTOs.Notifications;

/// <summary>
/// Response containing the authenticated user's unread notification count.
/// </summary>
public sealed class UnreadNotificationCountDto
{
    public int UnreadCount { get; init; }
}
