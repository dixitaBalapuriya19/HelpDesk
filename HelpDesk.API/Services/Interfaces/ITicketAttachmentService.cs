using HelpDesk.API.DTOs.TicketAttachments;
using Microsoft.AspNetCore.Http;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Streamed attachment download payload with canonical MIME type and download filename.
/// </summary>
public sealed record AttachmentDownloadResult(
    Stream Content,
    string ContentType,
    string FileName);

/// <summary>
/// Manages secure ticket attachment uploads, visibility-scoped listing, and authorized downloads.
/// </summary>
public interface ITicketAttachmentService
{
    Task<TicketOperationResult<AttachmentResponseDto>> UploadAttachmentAsync(
        Guid ticketId,
        Guid currentUserId,
        IFormFile? file,
        Guid? commentId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<IReadOnlyList<AttachmentResponseDto>>> GetAttachmentsAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<AttachmentDownloadResult>> DownloadAttachmentAsync(
        Guid ticketId,
        Guid attachmentId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
