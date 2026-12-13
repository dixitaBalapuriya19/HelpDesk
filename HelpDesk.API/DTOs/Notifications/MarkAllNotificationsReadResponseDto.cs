namespace HelpDesk.API.DTOs.Notifications;

/// <summary>
/// Response containing the count of unread notifications marked as read.
/// </summary>
public sealed class MarkAllNotificationsReadResponseDto
{
    public int UpdatedCount { get; init; }
}
