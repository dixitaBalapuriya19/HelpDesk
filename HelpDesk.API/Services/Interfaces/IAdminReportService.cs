using HelpDesk.API.DTOs.Reports;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines Admin-only, read-only SQL-aggregated reporting operations.
/// </summary>
public interface IAdminReportService
{
    Task<TicketOperationResult<AdminTicketOverviewReportDto>> GetTicketOverviewAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<CategoryTicketReportDto>> GetCategoryReportAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<AssignmentWorkloadReportDto>> GetAssignmentWorkloadReportAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<ApprovalSummaryReportDto>> GetApprovalSummaryReportAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<ResolutionReportDto>> GetResolutionReportAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Daily ticket created and resolved counts. Without bounds, covers the last 30 UTC days.</summary>
    Task<TicketOperationResult<TicketTrendReportDto>> GetTicketTrendsAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Reimbursement totals and request-status distribution for reimbursements created in the range.</summary>
    Task<TicketOperationResult<ReimbursementSummaryReportDto>> GetReimbursementSummaryAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
