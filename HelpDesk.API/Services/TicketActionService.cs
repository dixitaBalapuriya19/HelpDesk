using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <inheritdoc />
public sealed class TicketActionService : ITicketActionService
{
    private readonly HelpDeskDbContext _dbContext;

    public TicketActionService(HelpDeskDbContext dbContext) => _dbContext = dbContext;

    /// <inheritdoc />
    public async Task<TicketOperationResult<PermittedActionsDto>> GetPermittedActionsAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        const string notFound = "Ticket was not found.";

        if (ticketId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<PermittedActionsDto>.NotFound(notFound);
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext, currentUserId, cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<PermittedActionsDto>.NotFound(notFound);
        }

        var visible = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(), currentUserId, roles)
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.Status, t.RequesterId, t.AssignedToId })
            .FirstOrDefaultAsync(cancellationToken);

        if (visible is null)
        {
            return TicketOperationResult<PermittedActionsDto>.NotFound(notFound);
        }

        var ticket = await TicketActionContext.LoadAsync(
            _dbContext, ticketId, visible.Status, visible.RequesterId, visible.AssignedToId,
            currentUserId, roles, cancellationToken);

        var allowed = new List<TicketStatus>();
        string? statusBlocker = null;

        if (!ticket.IsRequesterOnlyActor)
        {
            foreach (var target in Enum.GetValues<TicketStatus>().Where(s => s != ticket.Status))
            {
                var denial = TicketActionPolicy.StatusChange(ticket, target);
                if (denial is null)
                {
                    allowed.Add(target);
                }
                else if (TicketActionPolicy.IsInTransitionTable(ticket.Status, target))
                {
                    statusBlocker ??= denial.Message;
                }
            }
        }

        var claimDenial = TicketActionPolicy.CreateClaim(ticket);
        var approvalDenial = TicketActionPolicy.RequestApproval(ticket);
        var actsAsStaff = !ticket.IsRequesterOnlyActor;

        return TicketOperationResult<PermittedActionsDto>.Success(new PermittedActionsDto
        {
            AllowedStatuses = allowed,
            StatusBlocker = statusBlocker,
            CanReopen = ticket.IsRequesterOnlyActor &&
                        TicketActionPolicy.StatusChange(ticket, TicketStatus.Reopened) is null,
            CanCreateReimbursement = claimDenial is null,
            // Only worth explaining while a claim is still missing from a reimbursement ticket.
            ReimbursementBlocker = ticket.IsReimbursement && ticket.ClaimRequestedAmount is null
                ? claimDenial?.Message
                : null,
            CanRequestApproval = approvalDenial is null,
            RequestApprovalBlocker = actsAsStaff ? approvalDenial?.Message : null,
            CanAccessInternalNotes = TicketCommentService.CanAccessInternalComments(
                currentUserId, roles, ticket.RequesterId, ticket.AssignedToId)
        });
    }
}
