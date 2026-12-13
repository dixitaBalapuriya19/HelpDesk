using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Durable outbox work item for asynchronous AI priority recommendation generation.
/// </summary>
public class AiPriorityWorkItem
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public AiPriorityWorkStatus Status { get; set; }

    public int AttemptCount { get; set; }

    public DateTimeOffset NextAttemptAtUtc { get; set; }

    public DateTimeOffset? LockedUntilUtc { get; set; }

    public Guid? LockToken { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public DateTimeOffset? ProcessedAtUtc { get; set; }

    public string? LastError { get; set; }

    public Ticket Ticket { get; set; } = null!;
}
