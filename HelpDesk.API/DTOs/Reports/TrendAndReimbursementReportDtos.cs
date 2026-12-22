using HelpDesk.API.DTOs.Reimbursements;

namespace HelpDesk.API.DTOs.Reports;

/// <summary>
/// Daily ticket volume across a UTC date range. Every day in the range appears, including days with zero activity.
/// </summary>
public sealed class TicketTrendReportDto
{
    public DateTimeOffset FromUtc { get; init; }

    public DateTimeOffset ToUtc { get; init; }

    public int TotalCreated { get; init; }

    public int TotalResolved { get; init; }

    public IReadOnlyList<TicketTrendPointDto> Points { get; init; } = [];
}

public sealed class TicketTrendPointDto
{
    public DateOnly Date { get; init; }

    public int CreatedCount { get; init; }

    public int ResolvedCount { get; init; }
}

/// <summary>
/// Reimbursement totals and request-status distribution for reimbursements created in a UTC date range.
/// </summary>
public sealed class ReimbursementSummaryReportDto
{
    public DateTimeOffset? FromUtc { get; init; }

    public DateTimeOffset? ToUtc { get; init; }

    public int TotalCount { get; init; }

    public decimal TotalRequestedAmount { get; init; }

    /// <summary>Sum of approved amounts. Only reimbursements with a recorded approved amount contribute.</summary>
    public decimal TotalApprovedAmount { get; init; }

    public IReadOnlyList<ReimbursementStatusBucketDto> ByStatus { get; init; } = [];
}

public sealed class ReimbursementStatusBucketDto
{
    public ReimbursementRequestStatus Status { get; init; }

    public int Count { get; init; }

    public decimal RequestedAmount { get; init; }

    public decimal ApprovedAmount { get; init; }
}
