using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Durable outbox entry for asynchronous, retryable outbound email delivery.
/// Stores only template parameters and recipient metadata (never sensitive ticket/payroll payloads).
/// </summary>
public class EmailOutboxItem
{
    public Guid Id { get; set; }

    public Guid EmailLogId { get; set; }

    public Guid? TicketId { get; set; }

    [Required]
    public string RecipientEmail { get; set; } = string.Empty;

    [Required]
    public string RecipientDisplayName { get; set; } = string.Empty;

    [Required]
    public string EmailType { get; set; } = string.Empty;

    public string? TicketNumber { get; set; }

    public TicketStatus? NewTicketStatus { get; set; }

    public EmailOutboxStatus Status { get; set; }

    public int AttemptCount { get; set; }

    public DateTimeOffset NextAttemptAtUtc { get; set; }

    public DateTimeOffset? LockedUntilUtc { get; set; }

    public Guid? LockToken { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? ProcessedAtUtc { get; set; }

    public string? LastError { get; set; }
}
