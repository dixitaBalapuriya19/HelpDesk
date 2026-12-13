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
}
