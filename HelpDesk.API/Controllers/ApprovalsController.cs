using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Approvals;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes ticket approval request creation, decision processing, and role-scoped history/queue endpoints.
/// </summary>
[ApiController]
[Route("api")]
[Authorize]
public class ApprovalsController : ControllerBase
{
    private readonly IApprovalService _approvalService;

    public ApprovalsController(IApprovalService approvalService)
    {
        _approvalService = approvalService;
    }

    /// <summary>
    /// Initiates a pending approval request on an InProgress, Blocked, or WaitingForApproval ticket
    /// (Admin or currently assigned Assignee).
    /// </summary>
    [HttpPost("tickets/{ticketId:guid}/approvals")]
    [EnableRateLimiting(RateLimitingPolicies.Write)]
    [Authorize(Roles = $"{AppRoles.Admin},{AppRoles.Assignee}")]
    [ProducesResponseType(typeof(ApprovalResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateApproval(
        Guid ticketId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CreateApprovalRequestDto? request = null,
        CancellationToken cancellationToken = default)
    {
        _ = request;

        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _approvalService.CreateApprovalAsync(
            ticketId,
            currentUserId,
            cancellationToken);

        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }

        return CreatedAtAction(
            nameof(GetTicketApprovals),
            new { ticketId },
            result.Data);
    }

    /// <summary>
    /// Retrieves approval history for a visible ticket in chronological order with pagination.
    /// </summary>
    [HttpGet("tickets/{ticketId:guid}/approvals")]
    [ProducesResponseType(typeof(ApprovalHistoryResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTicketApprovals(
        Guid ticketId,
        [FromQuery] ApprovalQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _approvalService.GetTicketApprovalsAsync(
            ticketId,
            currentUserId,
            queryParameters.Page,
            queryParameters.PageSize,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Lists approval requests across tickets with optional status and UTC date filters (Admin only).
    /// </summary>
    [HttpGet("approvals")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(ApprovalHistoryResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetApprovals(
        [FromQuery] ApprovalListQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _approvalService.GetApprovalsAsync(queryParameters, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves all pending approval requests across tickets (Admin only).
    /// </summary>
    [HttpGet("approvals/pending")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(ApprovalHistoryResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetPendingApprovals(
        [FromQuery] ApprovalQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _approvalService.GetPendingApprovalsAsync(
            currentUserId,
            queryParameters.Page,
            queryParameters.PageSize,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Approves or rejects a pending approval request (Admin only, excluding the ticket's Requester).
    /// </summary>
    [HttpPatch("approvals/{approvalId:guid}/decision")]
    [EnableRateLimiting(RateLimitingPolicies.Write)]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(ApprovalResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DecideApproval(
        Guid approvalId,
        [FromBody] ApprovalDecisionRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _approvalService.DecideApprovalAsync(
            approvalId,
            request,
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
            TicketOperationErrorKind.NotFound => NotFound(new { message = result.ErrorMessage ?? "Resource was not found." }),
            TicketOperationErrorKind.ValidationOrBusinessRule => BadRequest(new { message = result.ErrorMessage ?? "Invalid request." }),
            TicketOperationErrorKind.Forbidden => Forbid(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { message = result.ErrorMessage ?? "An unexpected error occurred." })
        };
}
