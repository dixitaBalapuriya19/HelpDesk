namespace HelpDesk.API.DTOs.Notifications;

/// <summary>
/// Paginated response containing the authenticated user's notifications and pagination metadata.
/// </summary>
public sealed class NotificationListResponseDto
{
    public IReadOnlyList<NotificationResponseDto> Items { get; init; } = [];

    public int TotalCount { get; init; }

    public int PageNumber { get; init; }

    public int PageSize { get; init; }

    public int TotalPages { get; init; }
}
