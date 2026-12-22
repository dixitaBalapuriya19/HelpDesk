using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Reports;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes Admin-only read-only reporting endpoints for ticket overview, categories, assignments, approvals, and resolution metrics.
/// </summary>
[ApiController]
[Route("api/admin/reports")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
[EnableRateLimiting(RateLimitingPolicies.Reports)]
public class AdminReportsController : ControllerBase
{
    private readonly IAdminReportService _adminReportService;

    public AdminReportsController(IAdminReportService adminReportService)
    {
        _adminReportService = adminReportService;
    }

    /// <summary>
    /// Returns ticket totals grouped by status and priority within an optional UTC date range.
    /// </summary>
    [HttpGet("overview")]
    [ProducesResponseType(typeof(AdminTicketOverviewReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetOverview(
        [FromQuery] ReportDateRangeQueryDto query,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _adminReportService.GetTicketOverviewAsync(query, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Returns ticket counts grouped by category and subcategory within an optional UTC date range.
    /// </summary>
    [HttpGet("categories")]
    [ProducesResponseType(typeof(CategoryTicketReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetCategories(
        [FromQuery] ReportDateRangeQueryDto query,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _adminReportService.GetCategoryReportAsync(query, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Returns assigned/unassigned ticket counts and active Assignee workload metrics.
    /// </summary>
    [HttpGet("assignments")]
    [ProducesResponseType(typeof(AssignmentWorkloadReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetAssignments(
        [FromQuery] ReportDateRangeQueryDto query,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _adminReportService.GetAssignmentWorkloadReportAsync(query, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Returns pending, approved, and rejected approval counts within an optional UTC date range.
    /// </summary>
    [HttpGet("approvals")]
    [ProducesResponseType(typeof(ApprovalSummaryReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetApprovals(
        [FromQuery] ReportDateRangeQueryDto query,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _adminReportService.GetApprovalSummaryReportAsync(query, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Returns resolved ticket count and average resolution time in hours within an optional UTC date range.
    /// </summary>
    [HttpGet("resolution")]
    [ProducesResponseType(typeof(ResolutionReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetResolution(
        [FromQuery] ReportDateRangeQueryDto query,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _adminReportService.GetResolutionReportAsync(query, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Returns daily created and resolved ticket counts for a UTC date range (default: last 30 days, maximum 366 days).
    /// </summary>
    [HttpGet("ticket-trends")]
    [ProducesResponseType(typeof(TicketTrendReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetTicketTrends(
        [FromQuery] ReportDateRangeQueryDto query,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _adminReportService.GetTicketTrendsAsync(query, currentUserId, cancellationToken);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Returns reimbursement totals (requested and approved amounts) and the request-status distribution
    /// for reimbursements created within an optional UTC date range.
    /// </summary>
    [HttpGet("reimbursements")]
    [ProducesResponseType(typeof(ReimbursementSummaryReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetReimbursementSummary(
        [FromQuery] ReportDateRangeQueryDto query,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _adminReportService.GetReimbursementSummaryAsync(query, currentUserId, cancellationToken);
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
