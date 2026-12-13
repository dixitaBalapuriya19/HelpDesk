using System.Security.Claims;
using HelpDesk.API.DTOs.Notifications;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes authenticated-user in-app notification retrieval and read-state endpoints.
/// </summary>
[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _notificationService;

    public NotificationsController(INotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    /// <summary>
    /// Retrieves paginated notifications belonging exclusively to the authenticated user.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(NotificationListResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetNotifications(
        [FromQuery] NotificationQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _notificationService.GetNotificationsAsync(
            currentUserId,
            queryParameters,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Returns the authenticated user's current unread notification count.
    /// </summary>
    [HttpGet("unread-count")]
    [ProducesResponseType(typeof(UnreadNotificationCountDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetUnreadCount(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _notificationService.GetUnreadCountAsync(currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Marks one notification belonging to the authenticated user as read.
    /// </summary>
    [HttpPatch("{notificationId:guid}/read")]
    [ProducesResponseType(typeof(NotificationResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkAsRead(
        Guid notificationId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _notificationService.MarkAsReadAsync(
            notificationId,
            currentUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Marks all unread notifications belonging to the authenticated user as read.
    /// </summary>
    [HttpPatch("read-all")]
    [ProducesResponseType(typeof(MarkAllNotificationsReadResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _notificationService.MarkAllAsReadAsync(currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? User.FindFirstValue("sub");

        return Guid.TryParse(userIdValue, out userId) && userId != Guid.Empty;
    }

    private IActionResult ToErrorResult<T>(TicketOperationResult<T> result) =>
        result.ErrorKind switch
        {
            TicketOperationErrorKind.NotFound => NotFound(new { message = result.ErrorMessage ?? "Notification was not found." }),
            TicketOperationErrorKind.ValidationOrBusinessRule => BadRequest(new { message = result.ErrorMessage ?? "Invalid request." }),
            TicketOperationErrorKind.Forbidden => Forbid(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { message = result.ErrorMessage ?? "An unexpected error occurred." })
        };
}
