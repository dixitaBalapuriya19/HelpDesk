using HelpDesk.API.DTOs.Approvals;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines approval request creation, decision processing, and role-scoped retrieval operations.
/// </summary>
public interface IApprovalService
{
    Task<TicketOperationResult<ApprovalResponseDto>> CreateApprovalAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<ApprovalHistoryResponseDto>> GetTicketApprovalsAsync(
        Guid ticketId,
        Guid currentUserId,
        int page = ApprovalQueryParametersDto.DefaultPage,
        int pageSize = ApprovalQueryParametersDto.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<ApprovalHistoryResponseDto>> GetPendingApprovalsAsync(
        Guid currentUserId,
        int page = ApprovalQueryParametersDto.DefaultPage,
        int pageSize = ApprovalQueryParametersDto.DefaultPageSize,
        CancellationToken cancellationToken = default);

    /// <summary>Lists approval requests across all tickets with optional status and date filters (Admin only).</summary>
    Task<TicketOperationResult<ApprovalHistoryResponseDto>> GetApprovalsAsync(
        ApprovalListQueryParametersDto queryParameters,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<ApprovalResponseDto>> DecideApprovalAsync(
        Guid approvalId,
        ApprovalDecisionRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
