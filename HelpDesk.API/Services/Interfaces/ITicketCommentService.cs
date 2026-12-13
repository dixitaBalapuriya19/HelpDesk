using HelpDesk.API.DTOs.TicketComments;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines immutable ticket comment creation and role-aware comment retrieval operations.
/// </summary>
public interface ITicketCommentService
{
    Task<TicketOperationResult<TicketCommentResponseDto>> CreateCommentAsync(
        Guid ticketId,
        Guid currentUserId,
        string message,
        bool isInternal,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<TicketCommentListResponseDto>> GetCommentsAsync(
        Guid ticketId,
        Guid currentUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default);
}
