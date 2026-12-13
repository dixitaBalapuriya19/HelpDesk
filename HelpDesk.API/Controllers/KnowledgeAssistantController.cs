using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes the Requester-only AI Employee Support Knowledge Assistant endpoint.
/// </summary>
[ApiController]
[Route("api/ai/knowledge-assistant")]
[Authorize(Roles = AppRoles.Requester)]
public class KnowledgeAssistantController : ControllerBase
{
    private readonly IKnowledgeAssistantService _knowledgeAssistantService;

    public KnowledgeAssistantController(IKnowledgeAssistantService knowledgeAssistantService)
    {
        _knowledgeAssistantService = knowledgeAssistantService;
    }

    /// <summary>
    /// Answers an authenticated Requester's question using curated HelpDesk knowledge articles.
    /// </summary>
    [HttpPost("ask")]
    [EnableRateLimiting(RateLimitingPolicies.Ai)]
    [ProducesResponseType(typeof(KnowledgeAssistantResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Ask(
        [FromBody] AskKnowledgeAssistantRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _knowledgeAssistantService.AskAsync(request, cancellationToken);
        if (!result.Succeeded)
        {
            return result.ErrorKind switch
            {
                TicketOperationErrorKind.ValidationOrBusinessRule => BadRequest(new { message = result.ErrorMessage }),
                TicketOperationErrorKind.Forbidden => Forbid(),
                TicketOperationErrorKind.NotFound => NotFound(new { message = result.ErrorMessage }),
                _ => StatusCode(StatusCodes.Status500InternalServerError, new { message = result.ErrorMessage })
            };
        }

        return Ok(result.Data);
    }
}
