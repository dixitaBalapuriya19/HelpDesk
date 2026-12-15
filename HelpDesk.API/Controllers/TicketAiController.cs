using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes Admin and assigned-Assignee endpoints for AI priority recommendations and ticket summaries.
/// </summary>
[ApiController]
[Route("api/tickets/{ticketId:guid}/ai")]
[Authorize(Roles = $"{AppRoles.Admin},{AppRoles.Assignee}")]
public class TicketAiController : ControllerBase
{
    private readonly IAiTicketService _aiTicketService;

    public TicketAiController(IAiTicketService aiTicketService)
    {
        _aiTicketService = aiTicketService;
    }

    /// <summary>
    /// Retrieves the latest AI priority recommendation for a ticket (Admin or currently assigned Assignee).
    /// </summary>
    [HttpGet("priority-recommendation")]
    [ProducesResponseType(typeof(AiPriorityRecommendationResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPriorityRecommendation(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _aiTicketService.GetPriorityRecommendationAsync(
            ticketId,
            currentUserId,
            cancellationToken);

        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }

        return result.Data is null ? NoContent() : Ok(result.Data);
    }

    /// <summary>
    /// Accepts or rejects an AI priority recommendation while preserving priority-change reason and history rules.
    /// </summary>
    [HttpPost("priority-recommendation/review")]
    [EnableRateLimiting(RateLimitingPolicies.Write)]
    [ProducesResponseType(typeof(AiPriorityRecommendationResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReviewPriorityRecommendation(
        Guid ticketId,
        [FromBody] ReviewAiPriorityRecommendationRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _aiTicketService.ReviewPriorityRecommendationAsync(
            ticketId,
            request,
            currentUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves the latest stored AI summary for a ticket (Admin or currently assigned Assignee).
    /// </summary>
    [HttpGet("summary")]
    [ProducesResponseType(typeof(TicketSummaryResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSummary(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _aiTicketService.GetTicketSummaryAsync(
            ticketId,
            currentUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Generates or refreshes an on-demand AI summary for a ticket (Admin or currently assigned Assignee).
    /// </summary>
    [HttpPost("summary")]
    [EnableRateLimiting(RateLimitingPolicies.Ai)]
    [ProducesResponseType(typeof(TicketSummaryResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GenerateOrRefreshSummary(
        Guid ticketId,
        [FromQuery] bool refresh = false,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] GenerateTicketSummaryRequestDto? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var effectiveRefresh = refresh || (request?.Refresh == true);
        var result = await _aiTicketService.GenerateOrRefreshSummaryAsync(
            ticketId,
            effectiveRefresh,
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
            TicketOperationErrorKind.Conflict => Conflict(new { message = result.ErrorMessage ?? "A concurrency conflict occurred." }),
            TicketOperationErrorKind.Forbidden => Forbid(),
            _ => StatusCode(
                StatusCodes.Status502BadGateway,
                new { message = result.ErrorMessage ?? "AI provider error." })
        };
}
