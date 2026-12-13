using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents metadata for a file attachment linked to a ticket and optionally a comment.
/// </summary>
public class Attachment
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public Guid? CommentId { get; set; }

    public Guid UploadedByUserId { get; set; }

    [Required]
    public string OriginalFileName { get; set; } = string.Empty;

    [Required]
    public string StoredFileName { get; set; } = string.Empty;

    [Required]
    public string ContentType { get; set; } = string.Empty;

    public long FileSizeBytes { get; set; }

    [Required]
    public string StoragePath { get; set; } = string.Empty;

    public DateTimeOffset UploadedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public TicketComment? Comment { get; set; }

    public ApplicationUser UploadedByUser { get; set; } = null!;
}
