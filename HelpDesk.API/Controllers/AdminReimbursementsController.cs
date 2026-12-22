using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Reimbursements;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes the Admin reimbursement review list across all tickets.
/// </summary>
[ApiController]
[Route("api/admin/reimbursements")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
[EnableRateLimiting(RateLimitingPolicies.Reports)]
public class AdminReimbursementsController : ControllerBase
{
    private readonly IReimbursementService _reimbursementService;

    public AdminReimbursementsController(IReimbursementService reimbursementService)
    {
        _reimbursementService = reimbursementService;
    }

    /// <summary>
    /// Lists reimbursements with optional request-status and UTC date filters, paginated in SQL (Admin only).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(AdminReimbursementListResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetReimbursements(
        [FromQuery] ReimbursementListQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _reimbursementService.GetAdminReimbursementsAsync(
            queryParameters,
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
