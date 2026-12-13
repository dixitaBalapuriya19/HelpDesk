using Microsoft.AspNetCore.Http;

namespace HelpDesk.API.DTOs.TicketAttachments;

/// <summary>
/// Multipart form payload for uploading an attachment to a ticket or comment.
/// </summary>
public sealed class UploadTicketAttachmentRequestDto
{
    public IFormFile? File { get; set; }

    public Guid? CommentId { get; set; }
}
