using HelpDesk.API.DTOs.Tickets;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines ticket status transition and status history retrieval operations.
/// </summary>
public interface ITicketStatusService
{
    Task<TicketOperationResult<TicketResponseDto>> UpdateTicketStatusAsync(
        Guid ticketId,
        UpdateTicketStatusRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<IReadOnlyList<TicketStatusHistoryDto>>> GetStatusHistoryAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
