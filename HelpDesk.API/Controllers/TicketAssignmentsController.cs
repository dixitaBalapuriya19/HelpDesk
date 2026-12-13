using System.Security.Claims;
using System.Text.Json;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Assignments;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes ticket assignment, unassignment, and assignment history endpoints.
/// </summary>
[ApiController]
[Route("api/tickets/{ticketId:guid}/assignment")]
[Authorize]
public class TicketAssignmentsController : ControllerBase
{
    private readonly ITicketAssignmentService _ticketAssignmentService;

    public TicketAssignmentsController(ITicketAssignmentService ticketAssignmentService)
    {
        _ticketAssignmentService = ticketAssignmentService;
    }

    /// <summary>
    /// Manually assigns a ticket to an eligible assignee (Admin only).
    /// </summary>
    [HttpPut("manual")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(TicketAssignmentResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignManually(
        Guid ticketId,
        [FromBody] ManualAssignTicketRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var adminUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketAssignmentService.AssignTicketManuallyAsync(
            ticketId,
            request.AssigneeId!.Value,
            adminUserId,
            request.AssignmentReason,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Automatically assigns a ticket to the lowest-workload eligible assignee (Admin only).
    /// </summary>
    [HttpPost("automatic")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(TicketAssignmentResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignAutomatically(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var adminUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketAssignmentService.AssignTicketAutomaticallyAsync(
            ticketId,
            adminUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Unassigns the current assignee from a ticket (Admin only).
    /// </summary>
    [HttpDelete]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(TicketAssignmentResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unassign(
        Guid ticketId,
        [FromQuery] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var adminUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var effectiveReason = reason;
        if (string.IsNullOrWhiteSpace(effectiveReason) &&
            Request.HasJsonContentType() &&
            Request.ContentLength is not 0)
        {
            try
            {
                var body = await Request.ReadFromJsonAsync<UnassignTicketRequestDto>(cancellationToken);
                effectiveReason = body?.Reason;
            }
            catch (JsonException)
            {
                return BadRequest(new { message = "Invalid unassignment request payload." });
            }
        }

        var result = await _ticketAssignmentService.UnassignTicketAsync(
            ticketId,
            adminUserId,
            effectiveReason,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves assignment history for a ticket (Admin or currently assigned Assignee).
    /// </summary>
    [HttpGet("history")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketAssignmentHistoryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetHistory(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketAssignmentService.GetAssignmentHistoryAsync(
            ticketId,
            currentUserId,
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
            TicketOperationErrorKind.NotFound => NotFound(new { message = result.ErrorMessage ?? "Ticket was not found." }),
            TicketOperationErrorKind.ValidationOrBusinessRule => BadRequest(new { message = result.ErrorMessage ?? "Invalid request." }),
            TicketOperationErrorKind.Forbidden => Forbid(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { message = result.ErrorMessage ?? "An unexpected error occurred." })
        };
}
