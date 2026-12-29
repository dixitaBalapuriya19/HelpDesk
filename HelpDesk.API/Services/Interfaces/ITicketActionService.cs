using HelpDesk.API.DTOs.Tickets;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>Reports which actions the signed-in user may take on a ticket.</summary>
public interface ITicketActionService
{
    Task<TicketOperationResult<PermittedActionsDto>> GetPermittedActionsAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
