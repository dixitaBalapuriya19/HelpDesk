using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Reports;

public sealed class TicketStatusCountDto
{
    public TicketStatus Status { get; init; }

    public int Count { get; init; }
}

public sealed class TicketPriorityCountDto
{
    public TicketPriority Priority { get; init; }

    public int Count { get; init; }
}

/// <summary>
/// Aggregated ticket counts by status and priority for Admin reporting.
/// </summary>
public sealed class AdminTicketOverviewReportDto
{
    public DateTimeOffset? FromUtc { get; init; }

    public DateTimeOffset? ToUtc { get; init; }

    public int TotalTickets { get; init; }

    public IReadOnlyList<TicketStatusCountDto> ByStatus { get; init; } = [];

    public IReadOnlyList<TicketPriorityCountDto> ByPriority { get; init; } = [];
}
