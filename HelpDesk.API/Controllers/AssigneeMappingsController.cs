using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Assignments;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes Admin-only endpoints for managing assignee-to-subcategory mappings.
/// </summary>
[ApiController]
[Route("api/assignee-mappings")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
public class AssigneeMappingsController : ControllerBase
{
    private readonly IAssigneeMappingService _assigneeMappingService;

    public AssigneeMappingsController(IAssigneeMappingService assigneeMappingService)
    {
        _assigneeMappingService = assigneeMappingService;
    }

    /// <summary>
    /// Creates an assignee-to-subcategory mapping.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(AssigneeMappingResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateMapping(
        [FromBody] CreateAssigneeMappingRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await _assigneeMappingService.CreateMappingAsync(request, cancellationToken);
        if (!result.Succeeded)
        {
            return result.ErrorKind switch
            {
                TicketOperationErrorKind.NotFound => NotFound(new { message = result.ErrorMessage ?? "Resource was not found." }),
                TicketOperationErrorKind.ValidationOrBusinessRule => BadRequest(new { message = result.ErrorMessage ?? "Invalid request." }),
                TicketOperationErrorKind.Forbidden => Forbid(),
                _ => StatusCode(StatusCodes.Status500InternalServerError, new { message = result.ErrorMessage ?? "An unexpected error occurred." })
            };
        }

        return CreatedAtAction(
            nameof(GetMappings),
            new { id = result.Data!.Id },
            result.Data);
    }

    /// <summary>
    /// Lists assignee-to-subcategory mappings with server-side filtering and pagination.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(AssigneeMappingListResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMappings(
        [FromQuery] AssigneeMappingQueryParametersDto queryParameters,
        CancellationToken cancellationToken)
    {
        var mappings = await _assigneeMappingService.GetMappingsAsync(queryParameters, cancellationToken);
        return Ok(mappings);
    }

    /// <summary>
    /// Removes an assignee-to-subcategory mapping without deleting tickets or assignment history.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteMapping(Guid id, CancellationToken cancellationToken)
    {
        var result = await _assigneeMappingService.DeleteMappingAsync(id, cancellationToken);
        if (!result.Succeeded)
        {
            return NotFound(new { message = result.ErrorMessage ?? "Assignee mapping was not found." });
        }

        return NoContent();
    }
}
