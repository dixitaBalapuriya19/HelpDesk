using HelpDesk.API.DTOs.Tickets;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines ticket priority update and priority history retrieval operations.
/// </summary>
public interface ITicketPriorityService
{
    Task<TicketOperationResult<TicketResponseDto>> UpdateTicketPriorityAsync(
        Guid ticketId,
        UpdateTicketPriorityRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<IReadOnlyList<TicketPriorityHistoryDto>>> GetPriorityHistoryAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
