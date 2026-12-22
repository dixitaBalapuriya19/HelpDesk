using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements centralized ticket status workflow validation, history auditing, and per-ticket locking.
/// </summary>
public sealed class TicketStatusService : ITicketStatusService
{
    private const int MaxRemarksLength = 500;

    private static readonly IReadOnlyDictionary<TicketStatus, IReadOnlySet<TicketStatus>> AllowedTransitions =
        new Dictionary<TicketStatus, IReadOnlySet<TicketStatus>>
        {
            [TicketStatus.New] = new HashSet<TicketStatus>
            {
                TicketStatus.InProgress
            },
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
            [TicketStatus.Resolved] = new HashSet<TicketStatus>
            {
                TicketStatus.Reopened
            },
            [TicketStatus.Reopened] = new HashSet<TicketStatus>
            {
                TicketStatus.InProgress
            }
        };

    private readonly HelpDeskDbContext _dbContext;
    private readonly INotificationService _notificationService;
    private readonly IEmailService _emailService;
    private readonly ILogger<TicketStatusService> _logger;
    private readonly IAuditService _auditService;

    public TicketStatusService(
        HelpDeskDbContext dbContext,
        INotificationService notificationService,
        IEmailService emailService,
        ILogger<TicketStatusService> logger,
        IAuditService auditService)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _emailService = emailService;
        _logger = logger;
        _auditService = auditService;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketResponseDto>> UpdateTicketStatusAsync(
        Guid ticketId,
        UpdateTicketStatusRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.NewStatus.HasValue || !Enum.IsDefined(request.NewStatus.Value))
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest("A valid NewStatus is required.");
        }

        if (!TryNormalizeRemarks(request.Remarks, out var normalizedRemarks, out var remarksError))
        {
            return TicketOperationResult<TicketResponseDto>.BadRequest(remarksError!);
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<TicketResponseDto>.Forbidden("Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<TicketResponseDto>.Forbidden("User account is inactive or does not exist.");
        }

        var isAdmin = roles.Contains(AppRoles.Admin);
        var isAssignee = roles.Contains(AppRoles.Assignee);
        var isRequester = roles.Contains(AppRoles.Requester);

        // Users lacking Admin, Assignee, and Requester roles can never update ticket status; fail early without leaking ID existence.
        if (!isAdmin && !isAssignee && !isRequester)
        {
            return TicketOperationResult<TicketResponseDto>.Forbidden(
                "You do not have permission to update ticket status.");
        }

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
        }

        Ticket? ticket = null;
        var addedHistories = new List<TicketStatusHistory>();
        IReadOnlyList<Notification> stagedNotifications = [];
        TicketResponseDto? updatedDto;
        string committedTicketNumber;
        TicketStatus committedStatus;
        IReadOnlyCollection<Guid> emailCandidateIds;

        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                // Canonical lock order:
                // 1. HelpDesk_AutoAssignment (coordinates open-ticket workload transitions like Resolved/Reopened)
                // 2. HelpDesk_TicketAssignment:{ticketId} (serializes per-ticket state, assignment, and history writes)
                // HelpDesk_AdminMembership is intentionally not acquired here.
                await SqlServerTransactionHelper.AcquireAppLockAsync(
                    _dbContext,
                    transaction,
                    SqlServerTransactionHelper.AutoAssignmentLockName,
                    SqlServerTransactionHelper.DefaultLockTimeoutMs,
                    cancellationToken);

                await SqlServerTransactionHelper.AcquireAppLockAsync(
                    _dbContext,
                    transaction,
                    $"HelpDesk_TicketAssignment:{ticketId:N}",
                    SqlServerTransactionHelper.DefaultLockTimeoutMs,
                    cancellationToken);

                ticket = await _dbContext.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
                if (ticket is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
                }

                var isAssignedToCaller = isAssignee && ticket.AssignedToId == currentUserId;
                var isOwnerRequester = isRequester && ticket.RequesterId == currentUserId;
                var canViewTicket = isAdmin || isAssignedToCaller || isOwnerRequester;

                if (!canViewTicket)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
                }

                var isRequesterOnlyActor = !isAdmin && !isAssignedToCaller;
                var targetStatus = request.NewStatus.Value;

                if (isRequesterOnlyActor)
                {
                    if (targetStatus != TicketStatus.Reopened && targetStatus != TicketStatus.InProgress)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                        return TicketOperationResult<TicketResponseDto>.Forbidden(
                            "Requesters can only reopen their own resolved tickets.");
                    }

                    if (ticket.Status != TicketStatus.Resolved)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);

                        if (targetStatus == TicketStatus.Reopened)
                        {
                            return TicketOperationResult<TicketResponseDto>.Conflict(
                                $"Only resolved tickets can be reopened. Current status is '{ticket.Status}'.");
                        }

                        return TicketOperationResult<TicketResponseDto>.Forbidden(
                            "Requesters can only reopen their own resolved tickets.");
                    }
                }
                else
                {
                    if (ticket.Status == targetStatus)
                    {
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);

                        var currentDto = await LoadTicketDtoAsync(ticket.Id, cancellationToken);
                        return currentDto is null
                            ? TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.")
                            : TicketOperationResult<TicketResponseDto>.Success(currentDto);
                    }

                    if (!IsTransitionAllowed(ticket.Status, targetStatus))
                    {
                        var currentStatus = ticket.Status;
                        await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                        return TicketOperationResult<TicketResponseDto>.Conflict(
                            $"Status transition from '{currentStatus}' to '{targetStatus}' is not allowed.");
                    }
                }

                var approvalStatuses = await _dbContext.Approvals
                    .AsNoTracking()
                    .Where(a => a.TicketId == ticket.Id)
                    .OrderByDescending(a => a.RequestedAtUtc)
                    .ThenByDescending(a => a.Id)
                    .Select(a => a.ApprovalStatus)
                    .ToListAsync(cancellationToken);

                var hasPendingApproval = approvalStatuses.Contains(ApprovalStatus.Pending);

                if (hasPendingApproval)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<TicketResponseDto>.BadRequest(
                        "Cannot manually change ticket status while an approval request is pending.");
                }

                if (targetStatus == TicketStatus.Resolved)
                {
                    var categoryInfo = await _dbContext.SubCategories
                        .AsNoTracking()
                        .Where(sc => sc.Id == ticket.SubCategoryId)
                        .Select(sc => new
                        {
                            CategoryName = sc.Category.Name,
                            SubCategoryName = sc.Name
                        })
                        .FirstOrDefaultAsync(cancellationToken);

                    if (categoryInfo is not null &&
                        ReimbursementService.IsExpenseReimbursementCategory(categoryInfo.CategoryName, categoryInfo.SubCategoryName))
                    {
                        var reimbursementDetail = await _dbContext.ReimbursementDetails
                            .AsNoTracking()
                            .Where(r => r.TicketId == ticket.Id)
                            .Select(r => new
                            {
                                r.RequestedAmount,
                                r.ApprovedAmount
                            })
                            .FirstOrDefaultAsync(cancellationToken);

                        if (reimbursementDetail is null)
                        {
                            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                            return TicketOperationResult<TicketResponseDto>.BadRequest(
                                "Reimbursement details must be created before resolving an Expense Reimbursement ticket.");
                        }

                        var approvalThreshold = await SystemSettingsService.GetEffectiveReimbursementThresholdAsync(
                            _dbContext,
                            cancellationToken);

                        if (reimbursementDetail.RequestedAmount > approvalThreshold)
                        {
                            var hasApprovedApproval = approvalStatuses.Contains(ApprovalStatus.Approved);
                            ApprovalStatus? latestApprovalStatus = approvalStatuses.Count > 0
                                ? approvalStatuses[0]
                                : null;

                            var isApprovedWithAmount = hasApprovedApproval && reimbursementDetail.ApprovedAmount.HasValue;
                            var isRejectedWithNoPending = latestApprovalStatus == ApprovalStatus.Rejected;

                            if (!isApprovedWithAmount && !isRejectedWithNoPending)
                            {
                                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                                return TicketOperationResult<TicketResponseDto>.BadRequest(
                                    "Expense Reimbursement tickets exceeding the configured approval threshold cannot be resolved until an approval is approved with an approved amount or the latest approval request is rejected.");
                            }
                        }
                    }
                }

                var now = DateTimeOffset.UtcNow;
                var oldStatus = ticket.Status;
                TicketStatus effectiveFinalStatus;

                if (isRequesterOnlyActor)
                {
                    // Reopening by the ticket owner transitions Resolved -> Reopened -> InProgress.
                    effectiveFinalStatus = TicketStatus.InProgress;
                    ticket.Status = TicketStatus.InProgress;
                    ticket.ResolvedAtUtc = null;
                    ticket.UpdatedAtUtc = now;

                    var reopenHistory = new TicketStatusHistory
                    {
                        Id = Guid.NewGuid(),
                        TicketId = ticket.Id,
                        OldStatus = oldStatus,
                        NewStatus = TicketStatus.Reopened,
                        ChangedByUserId = currentUserId,
                        Remarks = normalizedRemarks ?? "Ticket reopened by requester.",
                        ChangedAtUtc = now
                    };

                    var resumeHistory = new TicketStatusHistory
                    {
                        Id = Guid.NewGuid(),
                        TicketId = ticket.Id,
                        OldStatus = TicketStatus.Reopened,
                        NewStatus = TicketStatus.InProgress,
                        ChangedByUserId = currentUserId,
                        Remarks = "Ticket returned to In Progress upon requester reopening.",
                        ChangedAtUtc = now.AddMilliseconds(1)
                    };

                    addedHistories.Add(reopenHistory);
                    addedHistories.Add(resumeHistory);
                    _dbContext.TicketStatusHistories.AddRange(reopenHistory, resumeHistory);
                }
                else
                {
                    effectiveFinalStatus = targetStatus;
                    ticket.Status = targetStatus;
                    ticket.UpdatedAtUtc = now;

                    if (targetStatus == TicketStatus.Resolved)
                    {
                        ticket.ResolvedAtUtc = now;
                    }
                    else if (oldStatus == TicketStatus.Resolved && targetStatus == TicketStatus.Reopened)
                    {
                        ticket.ResolvedAtUtc = null;
                    }

                    var history = new TicketStatusHistory
                    {
                        Id = Guid.NewGuid(),
                        TicketId = ticket.Id,
                        OldStatus = oldStatus,
                        NewStatus = targetStatus,
                        ChangedByUserId = currentUserId,
                        Remarks = normalizedRemarks,
                        ChangedAtUtc = now
                    };

                    addedHistories.Add(history);
                    _dbContext.TicketStatusHistories.Add(history);
                }

                IReadOnlyCollection<Guid> candidateUserIds = ticket.AssignedToId.HasValue
                    ? [ticket.RequesterId, ticket.AssignedToId.Value]
                    : [ticket.RequesterId];

                var includeActiveAdmins = isRequesterOnlyActor && !ticket.AssignedToId.HasValue;
                var notificationMessage = isRequesterOnlyActor
                    ? $"Ticket {ticket.TicketNumber} was reopened by the requester and is now {effectiveFinalStatus}."
                    : $"Ticket {ticket.TicketNumber} status changed to {effectiveFinalStatus}.";

                stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                    ticket.Id,
                    candidateUserIds,
                    includeActiveAdmins: includeActiveAdmins,
                    excludedActorUserId: currentUserId,
                    title: isRequesterOnlyActor ? "Ticket reopened" : "Ticket status updated",
                    message: notificationMessage,
                    notificationType: NotificationTypes.TicketStatusChanged,
                    createdAtUtc: now,
                    cancellationToken);

                _auditService.Record(
                    "Tickets",
                    "StatusChanged",
                    ticket.Id.ToString(),
                    ticket.TicketNumber,
                    $"Ticket status changed to {effectiveFinalStatus}{(isRequesterOnlyActor ? " by the requester" : string.Empty)}.");

                await _dbContext.SaveChangesAsync(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Ticket {TicketId} status transitioned from {OldStatus} to {NewStatus} by user {UserId}.",
                    ticket.Id,
                    oldStatus,
                    effectiveFinalStatus,
                    currentUserId);

                committedTicketNumber = ticket.TicketNumber;
                committedStatus = effectiveFinalStatus;
                if (includeActiveAdmins)
                {
                    var normalizedAdminRole = AppRoles.Admin.ToUpperInvariant();
                    var activeAdminIds = await (
                        from u in _dbContext.Users.AsNoTracking()
                        join ur in _dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
                        join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
                        where u.IsActive && r.NormalizedName == normalizedAdminRole
                        select u.Id)
                        .Distinct()
                        .ToListAsync(cancellationToken);

                    emailCandidateIds = candidateUserIds
                        .Concat(activeAdminIds)
                        .Distinct()
                        .ToList();
                }
                else
                {
                    emailCandidateIds = candidateUserIds;
                }
                updatedDto = await LoadTicketDtoAsync(ticket.Id, cancellationToken);
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                foreach (var notification in stagedNotifications)
                {
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, notification);
                }

                foreach (var historyEntry in addedHistories)
                {
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, historyEntry);
                }

                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                throw;
            }
        }

        if (updatedDto is null)
        {
            return TicketOperationResult<TicketResponseDto>.NotFound("Ticket was not found.");
        }

        await PostCommitEmailDispatcher.TryExecuteAsync(
            () => _emailService.SendTicketStatusChangedEmailAsync(
                ticketId,
                committedTicketNumber,
                committedStatus,
                emailCandidateIds,
                currentUserId,
                CancellationToken.None),
            _logger,
            EmailTypes.TicketStatusChanged,
            ticketId);

        return TicketOperationResult<TicketResponseDto>.Success(updatedDto);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<IReadOnlyList<TicketStatusHistoryDto>>> GetStatusHistoryAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<IReadOnlyList<TicketStatusHistoryDto>>.NotFound("Ticket was not found.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<IReadOnlyList<TicketStatusHistoryDto>>.NotFound("Ticket was not found.");
        }

        var ticketExistsAndVisible = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .AnyAsync(t => t.Id == ticketId, cancellationToken);

        if (!ticketExistsAndVisible)
        {
            return TicketOperationResult<IReadOnlyList<TicketStatusHistoryDto>>.NotFound("Ticket was not found.");
        }

        var history = await _dbContext.TicketStatusHistories
            .AsNoTracking()
            .Where(h => h.TicketId == ticketId)
            .OrderBy(h => h.ChangedAtUtc)
            .ThenBy(h => h.Id)
            .Select(h => new TicketStatusHistoryDto
            {
                Id = h.Id,
                TicketId = h.TicketId,
                OldStatus = h.OldStatus,
                NewStatus = h.NewStatus,
                ChangedByUserId = h.ChangedByUserId,
                ChangedByName = (h.ChangedByUser.FirstName + " " + h.ChangedByUser.LastName).Trim(),
                Remarks = h.Remarks,
                ChangedAtUtc = h.ChangedAtUtc
            })
            .ToListAsync(cancellationToken);

        return TicketOperationResult<IReadOnlyList<TicketStatusHistoryDto>>.Success(history);
    }

    private Task<TicketResponseDto?> LoadTicketDtoAsync(Guid ticketId, CancellationToken cancellationToken) =>
        _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(TicketService.TicketProjection)
            .FirstOrDefaultAsync(cancellationToken);

    private static bool IsTransitionAllowed(TicketStatus currentStatus, TicketStatus targetStatus) =>
        AllowedTransitions.TryGetValue(currentStatus, out var allowedNext) &&
        allowedNext.Contains(targetStatus);

    private static bool TryNormalizeRemarks(
        string? rawRemarks,
        out string? normalizedRemarks,
        out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(rawRemarks))
        {
            normalizedRemarks = null;
            errorMessage = null;
            return true;
        }

        var trimmed = rawRemarks.Trim();
        if (trimmed.Length > MaxRemarksLength)
        {
            normalizedRemarks = null;
            errorMessage = $"Remarks must not exceed {MaxRemarksLength} characters.";
            return false;
        }

        normalizedRemarks = trimmed;
        errorMessage = null;
        return true;
    }
}
