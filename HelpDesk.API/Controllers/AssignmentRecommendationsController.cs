using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes Admin-only advisory AI ticket assignment recommendations.
/// </summary>
[ApiController]
[Route("api/ai/assignment/recommendations")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public class AssignmentRecommendationsController : ControllerBase
{
    private readonly IAssignmentRecommendationService _recommendationService;

    public AssignmentRecommendationsController(IAssignmentRecommendationService recommendationService)
    {
        _recommendationService = recommendationService;
    }

    /// <summary>
    /// Generates ranked advisory assignee recommendations for a ticket without modifying assignment state.
    /// </summary>
    [HttpPost("{ticketId:guid}")]
    [EnableRateLimiting(RateLimitingPolicies.Ai)]
    [ProducesResponseType(typeof(AssignmentRecommendationResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Recommend(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? User.FindFirstValue("sub");

        if (!Guid.TryParse(userIdValue, out var adminUserId) || adminUserId == Guid.Empty)
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _recommendationService.RecommendAsync(
            ticketId,
            adminUserId,
            cancellationToken);

        if (!result.Succeeded)
        {
            return result.ErrorKind switch
            {
                TicketOperationErrorKind.NotFound => NotFound(new { message = result.ErrorMessage ?? "Ticket was not found." }),
                TicketOperationErrorKind.Forbidden => Forbid(),
                TicketOperationErrorKind.ValidationOrBusinessRule => BadRequest(new { message = result.ErrorMessage }),
                _ => StatusCode(StatusCodes.Status500InternalServerError, new { message = result.ErrorMessage })
            };
        }

        return Ok(result.Data);
    }
}
