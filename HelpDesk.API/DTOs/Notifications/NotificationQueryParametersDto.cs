using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Notifications;

/// <summary>
/// Query parameters for filtering and paginating the authenticated user's notifications.
/// </summary>
public sealed class NotificationQueryParametersDto
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;

    public bool? IsRead { get; set; }
}
