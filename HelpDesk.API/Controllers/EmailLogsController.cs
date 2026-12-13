using System.Security.Claims;
using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.EmailLogs;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes Admin-only endpoints for monitoring and inspecting outbound email delivery logs.
/// </summary>
[ApiController]
[Route("api/email-logs")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public class EmailLogsController : ControllerBase
{
    private readonly IEmailLogService _emailLogService;

    public EmailLogsController(IEmailLogService emailLogService)
    {
        _emailLogService = emailLogService;
    }

    /// <summary>
    /// Retrieves paginated outbound email delivery logs with optional filtering (Admin only).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(EmailLogListResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetEmailLogs(
        [FromQuery] EmailLogQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _emailLogService.GetEmailLogsAsync(
            queryParameters,
            currentUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Retrieves safe delivery metadata for a single outbound email log entry by ID (Admin only).
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(EmailLogResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEmailLogById(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _emailLogService.GetEmailLogByIdAsync(
            id,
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
            TicketOperationErrorKind.NotFound => NotFound(new { message = result.ErrorMessage ?? "Email log was not found." }),
            TicketOperationErrorKind.ValidationOrBusinessRule => BadRequest(new { message = result.ErrorMessage ?? "Invalid request." }),
            TicketOperationErrorKind.Forbidden => Forbid(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { message = result.ErrorMessage ?? "An unexpected error occurred." })
        };
}
