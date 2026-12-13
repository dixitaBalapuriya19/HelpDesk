using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Assignments;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes assignee availability retrieval and update endpoints.
/// </summary>
[ApiController]
[Route("api/assignees")]
[Authorize]
public class AssigneesController : ControllerBase
{
    private readonly IAssigneeAvailabilityService _availabilityService;

    public AssigneesController(IAssigneeAvailabilityService availabilityService)
    {
        _availabilityService = availabilityService;
    }

    /// <summary>
    /// Retrieves the authenticated Assignee's own availability status.
    /// </summary>
    [HttpGet("me/availability")]
    [Authorize(Roles = AppRoles.Assignee)]
    [ProducesResponseType(typeof(AssigneeAvailabilityResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetOwnAvailability(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var assigneeId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _availabilityService.GetAvailabilityAsync(assigneeId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Updates the authenticated Assignee's own availability status.
    /// </summary>
    [HttpPut("me/availability")]
    [Authorize(Roles = AppRoles.Assignee)]
    [ProducesResponseType(typeof(AssigneeAvailabilityResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpdateOwnAvailability(
        [FromBody] UpdateAssigneeAvailabilityRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var assigneeId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _availabilityService.UpdateAvailabilityAsync(
            assigneeId,
            request.IsAvailable!.Value,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves an assignee's availability status (Admin only).
    /// </summary>
    [HttpGet("{assigneeId:guid}/availability")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(AssigneeAvailabilityResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAssigneeAvailability(
        Guid assigneeId,
        CancellationToken cancellationToken)
    {
        var result = await _availabilityService.GetAvailabilityAsync(assigneeId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Updates an assignee's availability status (Admin only).
    /// </summary>
    [HttpPut("{assigneeId:guid}/availability")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(AssigneeAvailabilityResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateAssigneeAvailability(
        Guid assigneeId,
        [FromBody] UpdateAssigneeAvailabilityRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _availabilityService.UpdateAvailabilityAsync(
            assigneeId,
            request.IsAvailable!.Value,
            cancellationToken);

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
            TicketOperationErrorKind.NotFound => NotFound(new { message = result.ErrorMessage ?? "Assignee was not found." }),
            TicketOperationErrorKind.ValidationOrBusinessRule => BadRequest(new { message = result.ErrorMessage ?? "Invalid request." }),
            TicketOperationErrorKind.Forbidden => Forbid(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { message = result.ErrorMessage ?? "An unexpected error occurred." })
        };
}
