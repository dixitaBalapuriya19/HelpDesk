using HelpDesk.API.DTOs.Assignments;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines manual assignment, automatic workload-based assignment, unassignment, and history retrieval operations.
/// </summary>
public interface ITicketAssignmentService
{
    Task<TicketOperationResult<TicketAssignmentResponseDto>> AssignTicketManuallyAsync(
        Guid ticketId,
        Guid assigneeId,
        Guid adminUserId,
        string? assignmentReason = null,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<TicketAssignmentResponseDto>> AssignTicketAutomaticallyAsync(
        Guid ticketId,
        Guid adminUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<TicketAssignmentResponseDto>> UnassignTicketAsync(
        Guid ticketId,
        Guid adminUserId,
        string? reason = null,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<IReadOnlyList<TicketAssignmentHistoryDto>>> GetAssignmentHistoryAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
