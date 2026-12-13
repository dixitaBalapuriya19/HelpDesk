using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.EmailLogs;

/// <summary>
/// Safe outbound email log projection returned to Administrators without sensitive bodies or credentials.
/// </summary>
public sealed class EmailLogResponseDto
{
    public Guid Id { get; init; }

    public Guid? TicketId { get; init; }

    public string RecipientEmail { get; init; } = string.Empty;

    public string Subject { get; init; } = string.Empty;

    public string EmailType { get; init; } = string.Empty;

    public EmailStatus Status { get; init; }

    public int AttemptCount { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTimeOffset? LastAttemptAtUtc { get; init; }

    public DateTimeOffset? SentAtUtc { get; init; }

    public string? ErrorMessage { get; init; }
}
