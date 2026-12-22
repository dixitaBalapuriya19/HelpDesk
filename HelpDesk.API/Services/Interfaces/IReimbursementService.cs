using HelpDesk.API.DTOs.Reimbursements;
using HelpDesk.API.Services.Interfaces;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines creation, retrieval, and pre-approval update operations for ticket expense reimbursements.
/// </summary>
public interface IReimbursementService
{
    Task<TicketOperationResult<ReimbursementDetailResponseDto>> CreateReimbursementAsync(
        Guid ticketId,
        CreateReimbursementDetailRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<ReimbursementDetailResponseDto>> GetReimbursementByTicketIdAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Lists reimbursements with request-status and date filters (Admin only).</summary>
    Task<TicketOperationResult<AdminReimbursementListResponseDto>> GetAdminReimbursementsAsync(
        ReimbursementListQueryParametersDto queryParameters,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<ReimbursementDetailResponseDto>> UpdateReimbursementAsync(
        Guid ticketId,
        UpdateReimbursementDetailRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
