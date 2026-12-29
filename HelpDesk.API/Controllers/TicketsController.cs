using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes ticket creation and role-aware ticket retrieval endpoints.
/// </summary>
[ApiController]
[Route("api/tickets")]
[Authorize]
public class TicketsController : ControllerBase
{
    private readonly ITicketService _ticketService;
    private readonly ITicketStatusService _ticketStatusService;
    private readonly ITicketPriorityService _ticketPriorityService;

    private readonly IOptions<TicketReminderOptions> _reminderOptions;

    public TicketsController(
        ITicketService ticketService,
        ITicketStatusService ticketStatusService,
        ITicketPriorityService ticketPriorityService,
        IOptions<TicketReminderOptions> reminderOptions)
    {
        _ticketService = ticketService;
        _ticketStatusService = ticketStatusService;
        _ticketPriorityService = ticketPriorityService;
        _reminderOptions = reminderOptions;
    }

    /// <summary>
    /// Creates a new support ticket. Requesters create tickets for themselves. Admins may create a ticket
    /// for themselves or, by supplying <c>RequesterUserId</c>, on behalf of an active employee.
    /// Authorization is enforced by the service against server-side role data.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting(RateLimitingPolicies.AiWrite)]
    [Authorize(Roles = $"{AppRoles.Requester},{AppRoles.Admin}")]
    [ProducesResponseType(typeof(TicketResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateTicket(
        [FromBody] CreateTicketRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var creatorUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketService.CreateTicketAsync(request, creatorUserId, cancellationToken);
        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }

        return CreatedAtAction(
            nameof(GetTicketById),
            new { id = result.Data!.Id },
            result.Data);
    }

    /// <summary>
    /// Lists tickets visible to the authenticated user with optional filtering and pagination.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(TicketListResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetTickets(
        [FromQuery] TicketQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketService.GetTicketsAsync(queryParameters, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves server-aggregated dashboard summary metrics for the authenticated Requester.
    /// </summary>
    [HttpGet("requester-summary")]
    [Authorize(Roles = AppRoles.Requester)]
    [ProducesResponseType(typeof(RequesterDashboardSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetRequesterSummary(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketService.GetRequesterDashboardSummaryAsync(currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves server-aggregated dashboard summary metrics for the authenticated Assignee.
    /// </summary>
    [HttpGet("assignee-summary")]
    [Authorize(Roles = AppRoles.Assignee)]
    [ProducesResponseType(typeof(AssigneeDashboardSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetAssigneeSummary(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var inactiveBeforeUtc = DateTimeOffset.UtcNow.AddHours(-_reminderOptions.Value.AssigneeInactivityHours);
        var result = await _ticketService.GetAssigneeDashboardSummaryAsync(
            currentUserId,
            cancellationToken,
            inactiveBeforeUtc);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves one ticket by ID if it exists and is visible to the authenticated user.
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(TicketResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTicketById(Guid id, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketService.GetTicketByIdAsync(id, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Transitions a ticket to a new workflow status (Admin, currently assigned Assignee, or ticket owner Requester reopening a resolved ticket).
    /// </summary>
    [HttpPatch("{ticketId:guid}/status")]
    [EnableRateLimiting(RateLimitingPolicies.Write)]
    [Authorize(Roles = $"{AppRoles.Admin},{AppRoles.Assignee},{AppRoles.Requester}")]
    [ProducesResponseType(typeof(TicketResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateTicketStatus(
        Guid ticketId,
        [FromBody] UpdateTicketStatusRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketStatusService.UpdateTicketStatusAsync(
            ticketId,
            request,
            currentUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// What the signed-in user may do on this ticket now. Follows the same visibility rules as reading it.
    /// </summary>
    [HttpGet("{ticketId:guid}/permitted-actions")]
    [ProducesResponseType(typeof(PermittedActionsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPermittedActions(
        Guid ticketId,
        [FromServices] ITicketActionService ticketActionService,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await ticketActionService.GetPermittedActionsAsync(ticketId, currentUserId, cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves status transition history for a visible ticket in chronological order.
    /// </summary>
    [HttpGet("{ticketId:guid}/status-history")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketStatusHistoryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetStatusHistory(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketStatusService.GetStatusHistoryAsync(
            ticketId,
            currentUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Updates a ticket's priority level (Admin or currently assigned Assignee).
    /// </summary>
    [HttpPatch("{ticketId:guid}/priority")]
    [EnableRateLimiting(RateLimitingPolicies.Write)]
    [Authorize(Roles = $"{AppRoles.Admin},{AppRoles.Assignee}")]
    [ProducesResponseType(typeof(TicketResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateTicketPriority(
        Guid ticketId,
        [FromBody] UpdateTicketPriorityRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketPriorityService.UpdateTicketPriorityAsync(
            ticketId,
            request,
            currentUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves priority change history for a visible ticket in chronological order.
    /// </summary>
    [HttpGet("{ticketId:guid}/priority-history")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketPriorityHistoryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPriorityHistory(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketPriorityService.GetPriorityHistoryAsync(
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
            TicketOperationErrorKind.Conflict => Conflict(new { message = result.ErrorMessage ?? "Operation conflicts with current ticket state." }),
            TicketOperationErrorKind.Forbidden => Forbid(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { message = result.ErrorMessage ?? "An unexpected error occurred." })
        };
}
