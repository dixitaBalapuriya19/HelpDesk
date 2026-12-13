using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents an outbound email delivery record and retry tracking entry.
/// </summary>
public class EmailLog
{
    public Guid Id { get; set; }

    public Guid? TicketId { get; set; }

    [Required]
    public string RecipientEmail { get; set; } = string.Empty;

    [Required]
    public string Subject { get; set; } = string.Empty;

    [Required]
    public string EmailType { get; set; } = string.Empty;

    public EmailStatus Status { get; set; }

    public string? ErrorMessage { get; set; }

    public int AttemptCount { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? LastAttemptAtUtc { get; set; }

    public DateTimeOffset? SentAtUtc { get; set; }

    public Ticket? Ticket { get; set; }
}
