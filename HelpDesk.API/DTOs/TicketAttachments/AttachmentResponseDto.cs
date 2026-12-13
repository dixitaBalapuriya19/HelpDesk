namespace HelpDesk.API.DTOs.TicketAttachments;

/// <summary>
/// Safe attachment metadata returned to callers without exposing physical storage paths.
/// </summary>
public sealed class AttachmentResponseDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public Guid? CommentId { get; init; }

    public Guid UploadedByUserId { get; init; }

    public string OriginalFileName { get; init; } = string.Empty;

    public string ContentType { get; init; } = string.Empty;

    public long FileSizeBytes { get; init; }

    public DateTimeOffset UploadedAtUtc { get; init; }
}
