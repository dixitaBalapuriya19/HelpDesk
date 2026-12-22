using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Audit;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Read-only access to the audit trail of administrative changes. Admins only.
/// </summary>
[ApiController]
[Route("api/admin/audit")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public class AdminAuditController : ControllerBase
{
    private readonly IAuditLogQueryService _auditLogQueryService;

    public AdminAuditController(IAuditLogQueryService auditLogQueryService)
    {
        _auditLogQueryService = auditLogQueryService;
    }

    /// <summary>Lists audit entries, newest first, with optional filters.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(AuditLogPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Get([FromQuery] AuditLogQueryDto query, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (query.FromDate.HasValue && query.ToDate.HasValue && query.FromDate > query.ToDate)
        {
            return BadRequest(new { message = "FromDate must be on or before ToDate." });
        }

        var result = await _auditLogQueryService.GetPageAsync(query, cancellationToken);
        return Ok(result);
    }
}
