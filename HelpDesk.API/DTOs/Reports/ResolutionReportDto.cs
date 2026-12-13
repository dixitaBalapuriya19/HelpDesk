namespace HelpDesk.API.DTOs.Reports;

/// <summary>
/// Aggregated ticket resolution metrics including resolved count and average resolution time.
/// </summary>
public sealed class ResolutionReportDto
{
    public DateTimeOffset? FromUtc { get; init; }

    public DateTimeOffset? ToUtc { get; init; }

    public int ResolvedTicketsCount { get; init; }

    public double? AverageResolutionHours { get; init; }
}
