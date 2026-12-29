using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// The single definition of who may do what on a ticket. Write operations and the
/// permitted-actions endpoint both call these rules, so the screens cannot drift from the server.
/// </summary>
internal static class TicketActionPolicy
{
    private static readonly IReadOnlyDictionary<TicketStatus, IReadOnlySet<TicketStatus>> AllowedTransitions =
        new Dictionary<TicketStatus, IReadOnlySet<TicketStatus>>
        {
            [TicketStatus.New] = new HashSet<TicketStatus> { TicketStatus.InProgress },
            [TicketStatus.InProgress] = new HashSet<TicketStatus>
            {
                TicketStatus.Blocked,
                TicketStatus.WaitingForApproval,
                TicketStatus.Resolved
            },
            [TicketStatus.Blocked] = new HashSet<TicketStatus>
            {
                TicketStatus.InProgress,
                TicketStatus.WaitingForApproval
            },
            [TicketStatus.WaitingForApproval] = new HashSet<TicketStatus>
            {
                TicketStatus.InProgress,
                TicketStatus.Resolved
            },
            [TicketStatus.Resolved] = new HashSet<TicketStatus> { TicketStatus.Reopened },
            [TicketStatus.Reopened] = new HashSet<TicketStatus> { TicketStatus.InProgress }
        };

    private const string RequesterReopenOnly = "Requesters can only reopen their own resolved tickets.";

    private const string CreateClaimRoles =
        "Only an administrator or the ticket's requester can create reimbursement details.";

    public static bool IsInTransitionTable(TicketStatus from, TicketStatus to) =>
        AllowedTransitions.TryGetValue(from, out var next) && next.Contains(to);

    /// <summary>
    /// Why the status change is refused, or null when it is allowed. A staff user choosing the current
    /// status is not a change; callers handle that case before asking.
    /// </summary>
    public static Denial? StatusChange(TicketActionContext ticket, TicketStatus target)
    {
        if (ticket.IsRequesterOnlyActor)
        {
            if (target != TicketStatus.Reopened && target != TicketStatus.InProgress)
            {
                return Denial.Forbidden(RequesterReopenOnly);
            }

            if (ticket.Status != TicketStatus.Resolved)
            {
                return target == TicketStatus.Reopened
                    ? Denial.Conflict($"Only resolved tickets can be reopened. Current status is '{ticket.Status}'.")
                    : Denial.Forbidden(RequesterReopenOnly);
            }
        }
        else if (!IsInTransitionTable(ticket.Status, target))
        {
            return Denial.Conflict($"Status transition from '{ticket.Status}' to '{target}' is not allowed.");
        }

        if (ticket.HasPendingApproval)
        {
            return Denial.Rule("Cannot manually change ticket status while an approval request is pending.");
        }

        if (target != TicketStatus.Resolved || !ticket.IsReimbursement)
        {
            return null;
        }

        if (ticket.ClaimRequestedAmount is null)
        {
            return Denial.Rule("Reimbursement details must be created before resolving an Expense Reimbursement ticket.");
        }

        if (ticket.ClaimRequestedAmount > ticket.ApprovalThreshold)
        {
            var approvedWithAmount =
                ticket.ApprovalsNewestFirst.Contains(ApprovalStatus.Approved) && ticket.ClaimApprovedAmount.HasValue;
            var latestRejected =
                ticket.ApprovalsNewestFirst.Count > 0 && ticket.ApprovalsNewestFirst[0] == ApprovalStatus.Rejected;

            if (!approvedWithAmount && !latestRejected)
            {
                return Denial.Rule(
                    "Expense Reimbursement tickets exceeding the configured approval threshold cannot be resolved until an approval is approved with an approved amount or the latest approval request is rejected.");
            }
        }

        return null;
    }

    public static Denial? CreateClaim(TicketActionContext ticket)
    {
        if (!ticket.IsAdmin && !ticket.IsRequester)
        {
            return Denial.Forbidden(CreateClaimRoles);
        }

        if (!ticket.CanView)
        {
            return Denial.NotFound("Ticket was not found.");
        }

        if (!ticket.IsAdmin && ticket.RequesterId != ticket.UserId)
        {
            return Denial.Forbidden(CreateClaimRoles);
        }

        if (!ticket.IsReimbursement)
        {
            return Denial.Rule(
                "Reimbursement details are supported only for Finance & Payroll - Expense Reimbursement tickets.");
        }

        if (ticket.Status != TicketStatus.New &&
            ticket.Status != TicketStatus.InProgress &&
            ticket.Status != TicketStatus.Blocked)
        {
            return Denial.Rule($"Cannot create reimbursement details when ticket status is '{ticket.Status}'.");
        }

        return ticket.ClaimRequestedAmount is null
            ? null
            : Denial.Rule("Reimbursement details already exist for this ticket.");
    }

    public static Denial? RequestApproval(TicketActionContext ticket)
    {
        if (!ticket.IsAdmin && !ticket.IsAssignee)
        {
            return Denial.Forbidden("You do not have permission to create approval requests.");
        }

        if (!ticket.CanView)
        {
            return Denial.NotFound("Ticket was not found.");
        }

        if (!ticket.IsAdmin && !ticket.IsAssignedAssignee)
        {
            return Denial.Forbidden(
                "Only an administrator or the currently assigned assignee can create approval requests.");
        }

        if (ticket.Status != TicketStatus.InProgress &&
            ticket.Status != TicketStatus.Blocked &&
            ticket.Status != TicketStatus.WaitingForApproval)
        {
            return Denial.Rule($"Cannot initiate an approval request when ticket status is '{ticket.Status}'.");
        }

        if (ticket.HasPendingApproval)
        {
            return Denial.Rule("A pending approval request already exists for this ticket.");
        }

        if (ticket.IsReimbursement)
        {
            if (ticket.ClaimRequestedAmount is null)
            {
                return Denial.Rule("Reimbursement details must be created before initiating an approval request.");
            }

            if (ticket.ClaimApprovedAmount.HasValue ||
                ticket.ApprovalsNewestFirst.Contains(ApprovalStatus.Approved))
            {
                return Denial.Rule("Cannot create a new approval request after the reimbursement has been approved.");
            }
        }

        return ticket.HasOtherEligibleAdmin ? null : Denial.Rule(NoEligibleDecider);
    }

    public const string OwnTicketDecision = "Administrators cannot approve or reject their own tickets.";

    public const string OwnRequestDecision =
        "You cannot approve or reject an approval request you created. Another administrator must decide it.";

    public const string NoEligibleDecider =
        "No other active administrator is able to decide this approval request, so it cannot be created.";

    /// <summary>Why this administrator may not decide the request, or null when they may.</summary>
    public static string? SelfDecisionBlocker(Guid deciderId, Guid ticketRequesterId, Guid approvalRequestedById)
    {
        if (ticketRequesterId == deciderId)
        {
            return OwnTicketDecision;
        }

        return approvalRequestedById == deciderId ? OwnRequestDecision : null;
    }

    /// <summary>
    /// True when an active administrator other than the person asking, and other than the ticket's
    /// requester, exists to decide a new request.
    /// </summary>
    public static Task<bool> HasOtherEligibleAdminAsync(
        HelpDeskDbContext dbContext,
        Guid requestedById,
        Guid ticketRequesterId,
        CancellationToken cancellationToken)
    {
        var adminRole = AppRoles.Admin.ToUpperInvariant();

        return (
            from u in dbContext.Users.AsNoTracking()
            join ur in dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join r in dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where u.IsActive
                && r.NormalizedName == adminRole
                && u.Id != requestedById
                && u.Id != ticketRequesterId
            select u.Id)
            .AnyAsync(cancellationToken);
    }
}
