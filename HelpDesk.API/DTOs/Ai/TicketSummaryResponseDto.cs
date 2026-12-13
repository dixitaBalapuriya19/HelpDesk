namespace HelpDesk.API.DTOs.Ai;

/// <summary>
/// Safe projection of a stored AI-generated ticket summary.
/// </summary>
public sealed class TicketSummaryResponseDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public string SummaryText { get; init; } = string.Empty;

    public string? ModelName { get; init; }

    public Guid GeneratedByUserId { get; init; }

    public string GeneratedByName { get; init; } = string.Empty;

    public DateTimeOffset GeneratedAtUtc { get; init; }

    public DateTimeOffset SourceUpdatedAtUtc { get; init; }

    public bool IsStale { get; init; }
}
