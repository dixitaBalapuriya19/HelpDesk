using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>Why an action is refused, in the same terms the write operations report it.</summary>
internal sealed record Denial(TicketOperationErrorKind Kind, string Message)
{
    public static Denial Forbidden(string message) => new(TicketOperationErrorKind.Forbidden, message);

    public static Denial NotFound(string message) => new(TicketOperationErrorKind.NotFound, message);

    public static Denial Conflict(string message) => new(TicketOperationErrorKind.Conflict, message);

    public static Denial Rule(string message) => new(TicketOperationErrorKind.ValidationOrBusinessRule, message);

    public TicketOperationResult<T> ToResult<T>() => Kind switch
    {
        TicketOperationErrorKind.Forbidden => TicketOperationResult<T>.Forbidden(Message),
        TicketOperationErrorKind.NotFound => TicketOperationResult<T>.NotFound(Message),
        TicketOperationErrorKind.Conflict => TicketOperationResult<T>.Conflict(Message),
        _ => TicketOperationResult<T>.BadRequest(Message)
    };
}

/// <summary>Everything the ticket action rules depend on, read once for one user and one ticket.</summary>
internal sealed record TicketActionContext
{
    public required Guid UserId { get; init; }
    public required IReadOnlySet<string> Roles { get; init; }
    public required TicketStatus Status { get; init; }
    public required Guid RequesterId { get; init; }
    public required Guid? AssignedToId { get; init; }
    public required bool IsReimbursement { get; init; }
    public required decimal? ClaimRequestedAmount { get; init; }
    public required decimal? ClaimApprovedAmount { get; init; }
    public required IReadOnlyList<ApprovalStatus> ApprovalsNewestFirst { get; init; }
    public required decimal ApprovalThreshold { get; init; }
    public required bool HasOtherEligibleAdmin { get; init; }

    public bool IsAdmin => Roles.Contains(AppRoles.Admin);
    public bool IsAssignee => Roles.Contains(AppRoles.Assignee);
    public bool IsRequester => Roles.Contains(AppRoles.Requester);
    public bool IsAssignedAssignee => IsAssignee && AssignedToId == UserId;
    public bool CanView => IsAdmin || IsAssignedAssignee || (IsRequester && RequesterId == UserId);
    public bool IsRequesterOnlyActor => !IsAdmin && !IsAssignedAssignee;
    public bool HasPendingApproval => ApprovalsNewestFirst.Contains(ApprovalStatus.Pending);

    public static async Task<TicketActionContext> LoadAsync(
        HelpDeskDbContext dbContext,
        Guid ticketId,
        TicketStatus status,
        Guid requesterId,
        Guid? assignedToId,
        Guid userId,
        IReadOnlySet<string> roles,
        CancellationToken cancellationToken)
    {
        var category = await dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(t => new { CategoryName = t.SubCategory.Category.Name, SubCategoryName = t.SubCategory.Name })
            .FirstOrDefaultAsync(cancellationToken);

        var claim = await dbContext.ReimbursementDetails
            .AsNoTracking()
            .Where(r => r.TicketId == ticketId)
            .Select(r => new { r.RequestedAmount, r.ApprovedAmount })
            .FirstOrDefaultAsync(cancellationToken);

        var approvals = await dbContext.Approvals
            .AsNoTracking()
            .Where(a => a.TicketId == ticketId)
            .OrderByDescending(a => a.RequestedAtUtc)
            .ThenByDescending(a => a.Id)
            .Select(a => a.ApprovalStatus)
            .ToListAsync(cancellationToken);

        return new TicketActionContext
        {
            UserId = userId,
            Roles = roles,
            Status = status,
            RequesterId = requesterId,
            AssignedToId = assignedToId,
            IsReimbursement = category is not null &&
                ReimbursementService.IsExpenseReimbursementCategory(category.CategoryName, category.SubCategoryName),
            ClaimRequestedAmount = claim?.RequestedAmount,
            ClaimApprovedAmount = claim?.ApprovedAmount,
            ApprovalsNewestFirst = approvals,
            ApprovalThreshold = await SystemSettingsService.GetEffectiveReimbursementThresholdAsync(
                dbContext, cancellationToken),
            HasOtherEligibleAdmin = await TicketActionPolicy.HasOtherEligibleAdminAsync(
                dbContext, userId, requesterId, cancellationToken)
        };
    }
}
