using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Reimbursements;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes expense reimbursement creation, retrieval, and pre-approval update endpoints for reimbursement tickets.
/// </summary>
[ApiController]
[Route("api/tickets/{ticketId:guid}/reimbursement")]
[Authorize]
public class ReimbursementsController : ControllerBase
{
    private readonly IReimbursementService _reimbursementService;

    public ReimbursementsController(IReimbursementService reimbursementService)
    {
        _reimbursementService = reimbursementService;
    }

    /// <summary>
    /// Creates reimbursement details for a Finance &amp; Payroll - Expense Reimbursement ticket
    /// (ticket Requester or Admin).
    /// </summary>
    [HttpPost]
    [EnableRateLimiting(RateLimitingPolicies.Write)]
    [Authorize(Roles = $"{AppRoles.Admin},{AppRoles.Requester}")]
    [ProducesResponseType(typeof(ReimbursementDetailResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateReimbursement(
        Guid ticketId,
        [FromBody] CreateReimbursementDetailRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _reimbursementService.CreateReimbursementAsync(
            ticketId,
            request,
            currentUserId,
            cancellationToken);

        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }

        return CreatedAtAction(
            nameof(GetReimbursement),
            new { ticketId },
            result.Data);
    }

    /// <summary>
    /// Retrieves reimbursement details for a visible Expense Reimbursement ticket.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(ReimbursementDetailResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReimbursement(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _reimbursementService.GetReimbursementByTicketIdAsync(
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
    /// Updates reimbursement details prior to final approval (ticket Requester or Admin).
    /// </summary>
    [HttpPut]
    [EnableRateLimiting(RateLimitingPolicies.Write)]
    [Authorize(Roles = $"{AppRoles.Admin},{AppRoles.Requester}")]
    [ProducesResponseType(typeof(ReimbursementDetailResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateReimbursement(
        Guid ticketId,
        [FromBody] UpdateReimbursementDetailRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _reimbursementService.UpdateReimbursementAsync(
            ticketId,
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
