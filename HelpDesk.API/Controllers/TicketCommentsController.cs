using System.Security.Claims;
using HelpDesk.API.DTOs.TicketComments;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using HelpDesk.API.Constants;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes immutable ticket comment creation and role-aware retrieval endpoints.
/// </summary>
[ApiController]
[Route("api/tickets/{ticketId:guid}/comments")]
[Authorize]
public class TicketCommentsController : ControllerBase
{
    private readonly ITicketCommentService _ticketCommentService;

    public TicketCommentsController(ITicketCommentService ticketCommentService)
    {
        _ticketCommentService = ticketCommentService;
    }

    /// <summary>
    /// Adds a public or internal comment to a visible support ticket.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting(RateLimitingPolicies.Write)]
    [ProducesResponseType(typeof(TicketCommentResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateComment(
        Guid ticketId,
        [FromBody] CreateTicketCommentRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketCommentService.CreateCommentAsync(
            ticketId,
            currentUserId,
            request.Message,
            request.IsInternal,
            cancellationToken);

        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }

        return CreatedAtAction(
            nameof(GetComments),
            new { ticketId },
            result.Data);
    }

    /// <summary>
    /// Retrieves visible comments for a ticket in chronological order with pagination.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(TicketCommentListResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetComments(
        Guid ticketId,
        [FromQuery] TicketCommentQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketCommentService.GetCommentsAsync(
            ticketId,
            currentUserId,
            queryParameters.Page,
            queryParameters.PageSize,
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
