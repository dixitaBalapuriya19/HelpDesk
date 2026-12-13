using System.Security.Claims;
using HelpDesk.API.DTOs.TicketAttachments;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

using HelpDesk.API.Constants;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.API.Controllers;

/// <summary>
/// Exposes immutable ticket attachment upload, visibility-filtered listing, and secure download endpoints.
/// </summary>
[ApiController]
[Route("api/tickets/{ticketId:guid}/attachments")]
[Authorize]
public class TicketAttachmentsController : ControllerBase
{
    private readonly ITicketAttachmentService _ticketAttachmentService;

    public TicketAttachmentsController(ITicketAttachmentService ticketAttachmentService)
    {
        _ticketAttachmentService = ticketAttachmentService;
    }

    /// <summary>
    /// Uploads an attachment to a visible ticket or one of its visible comments.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting(RateLimitingPolicies.Upload)]
    [Consumes("multipart/form-data")]
    [ServiceFilter(typeof(AttachmentUploadRequestLimitFilter))]
    [ProducesResponseType(typeof(AttachmentResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> UploadAttachment(
        Guid ticketId,
        [FromForm] UploadTicketAttachmentRequestDto request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketAttachmentService.UploadAttachmentAsync(
            ticketId,
            currentUserId,
            request.File,
            request.CommentId,
            cancellationToken);

        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }

        return CreatedAtAction(
            nameof(DownloadAttachment),
            new { ticketId, attachmentId = result.Data!.Id },
            result.Data);
    }

    /// <summary>
    /// Lists visible attachment metadata for a ticket in chronological order.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AttachmentResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAttachments(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketAttachmentService.GetAttachmentsAsync(
            ticketId,
            currentUserId,
            cancellationToken);

        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    /// <summary>
    /// Downloads an authorized attachment file stream using canonical media headers.
    /// </summary>
    [HttpGet("{attachmentId:guid}/download")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadAttachment(
        Guid ticketId,
        Guid attachmentId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized(new { message = "Invalid authentication token." });
        }

        var result = await _ticketAttachmentService.DownloadAttachmentAsync(
            ticketId,
            attachmentId,
            currentUserId,
            cancellationToken);

        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        return File(
            result.Data!.Content,
            result.Data.ContentType,
            result.Data.FileName,
            enableRangeProcessing: true);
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
            TicketOperationErrorKind.Conflict => Conflict(new { message = result.ErrorMessage ?? "Operation conflicts with current resource state." }),
            TicketOperationErrorKind.PayloadTooLarge => StatusCode(StatusCodes.Status413PayloadTooLarge, new { message = result.ErrorMessage ?? "Uploaded file exceeds allowed size limits." }),
            TicketOperationErrorKind.Forbidden => Forbid(),
            _ => StatusCode(
                StatusCodes.Status500InternalServerError,
                new { message = result.ErrorMessage ?? "An unexpected error occurred." })
        };
}

/// <summary>
/// Aligns Kestrel's per-request body limit on attachment uploads with configured AttachmentStorageOptions.
/// </summary>
public sealed class AttachmentUploadRequestLimitFilter : IResourceFilter
{
    private readonly long _maxRequestBodySize;

    public AttachmentUploadRequestLimitFilter(IOptions<AttachmentStorageOptions> options)
    {
        _maxRequestBodySize = options.Value.MaxFileSizeBytes +
                              AttachmentStorageOptions.MultipartEnvelopeOverheadBytes;
    }

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var maxRequestBodySizeFeature = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (maxRequestBodySizeFeature is { IsReadOnly: false })
        {
            maxRequestBodySizeFeature.MaxRequestBodySize = _maxRequestBodySize;
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
