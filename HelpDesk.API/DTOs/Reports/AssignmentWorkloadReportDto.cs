namespace HelpDesk.API.DTOs.Reports;

public sealed class AssigneeWorkloadItemDto
{
    public Guid AssigneeId { get; init; }

    public string AssigneeName { get; init; } = string.Empty;

    public bool IsAvailable { get; init; }

    public int OpenWorkloadCount { get; init; }

    public int AssignedInPeriodCount { get; init; }
}

/// <summary>
/// Aggregated assignment distribution and active Assignee workload report.
/// </summary>
public sealed class AssignmentWorkloadReportDto
{
    public DateTimeOffset? FromUtc { get; init; }

    public DateTimeOffset? ToUtc { get; init; }

    public int TotalTickets { get; init; }

    public int AssignedTickets { get; init; }

    public int UnassignedTickets { get; init; }

    public IReadOnlyList<AssigneeWorkloadItemDto> AssigneeWorkloads { get; init; } = [];
}
