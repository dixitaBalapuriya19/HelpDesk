namespace HelpDesk.API.DTOs.Reports;

/// <summary>
/// Aggregated approval status counts without exposing financial or payroll details.
/// </summary>
public sealed class ApprovalSummaryReportDto
{
    public DateTimeOffset? FromUtc { get; init; }

    public DateTimeOffset? ToUtc { get; init; }

    public int TotalApprovals { get; init; }

    public int PendingCount { get; init; }

    public int ApprovedCount { get; init; }

    public int RejectedCount { get; init; }
}
