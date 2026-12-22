using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Tickets;

public sealed class TicketStatusCountDto
{
    public TicketStatus Status { get; set; }

    public int Count { get; set; }
}

public sealed class TicketPriorityCountDto
{
    public TicketPriority Priority { get; set; }

    public int Count { get; set; }
}

public sealed class RequesterDashboardSummaryDto
{
    public int TotalTickets { get; set; }

    public int OpenCount { get; set; }

    public int InProgressCount { get; set; }

    public int ResolvedCount { get; set; }

    public int ReimbursementCount { get; set; }

    public int WaitingApprovalCount { get; set; }

    public int HighPriorityCount { get; set; }

    public int AttentionCount { get; set; }

    public IReadOnlyList<TicketStatusCountDto> StatusCounts { get; set; } = [];

    public IReadOnlyList<TicketPriorityCountDto> PriorityCounts { get; set; } = [];

    public IReadOnlyList<TicketResponseDto> RecentTickets { get; set; } = [];
}

public sealed class AssigneeDashboardSummaryDto
{
    public int TotalAssignedCount { get; set; }

    /// <summary>
    /// Open assigned tickets (New, InProgress, Blocked or Reopened) with no update within the configured
    /// inactivity window, i.e. the tickets that would trigger an inactivity reminder.
    /// </summary>
    public int StaleAssignedCount { get; set; }

    public int OpenAssignedCount { get; set; }

    public int NewOrReopenedCount { get; set; }

    public int InProgressCount { get; set; }

    public int ResolvedCount { get; set; }

    public int OpenCriticalCount { get; set; }

    public int OpenHighCount { get; set; }

    public int OpenMediumCount { get; set; }

    public int OpenLowCount { get; set; }

    public IReadOnlyList<TicketStatusCountDto> StatusCounts { get; set; } = [];

    public IReadOnlyList<TicketPriorityCountDto> PriorityCounts { get; set; } = [];

    public IReadOnlyList<TicketResponseDto> RecentAssignedTickets { get; set; } = [];
}
