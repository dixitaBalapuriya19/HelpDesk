using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Assignments;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements manual assignment, automatic workload-based assignment, unassignment,
/// and assignment history retrieval with transactional SQL Server locking.
/// </summary>
public sealed class TicketAssignmentService : ITicketAssignmentService
{
    private readonly HelpDeskDbContext _dbContext;
    private readonly INotificationService _notificationService;
    private readonly IEmailService _emailService;
    private readonly ILogger<TicketAssignmentService> _logger;
    private readonly IAuditService _auditService;

    public TicketAssignmentService(
        HelpDeskDbContext dbContext,
        INotificationService notificationService,
        IEmailService emailService,
        ILogger<TicketAssignmentService> logger,
        IAuditService auditService)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _emailService = emailService;
        _logger = logger;
        _auditService = auditService;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketAssignmentResponseDto>> AssignTicketManuallyAsync(
        Guid ticketId,
        Guid assigneeId,
        Guid adminUserId,
        string? assignmentReason = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.NotFound("Ticket was not found.");
        }

        if (assigneeId == Guid.Empty)
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.BadRequest("A valid AssigneeId is required.");
        }

        if (!TryNormalizeOptionalReason(assignmentReason, out var normalizedReason, out var reasonError))
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.BadRequest(reasonError!);
        }

        var (adminActive, adminRoles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            adminUserId,
            cancellationToken);
        if (!adminActive || !adminRoles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.Forbidden(
                "Only active administrators can assign tickets.");
        }

        Ticket? ticket = null;
        TicketAssignmentHistory? history = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        TicketAssignmentResponseDto responseDto;
        string committedTicketNumber;
        Guid committedRequesterId;
        bool isReassignment;

        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                await AcquireAssignmentLocksAsync(transaction, ticketId, cancellationToken);

                ticket = await _dbContext.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
                if (ticket is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return TicketOperationResult<TicketAssignmentResponseDto>.NotFound("Ticket was not found.");
                }

                var eligibility = await ValidateManualAssigneeEligibilityAsync(
                    assigneeId,
                    ticket.SubCategoryId,
                    cancellationToken);
                if (!eligibility.IsEligible)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<TicketAssignmentResponseDto>.BadRequest(eligibility.ErrorMessage!);
                }

                if (ticket.AssignedToId == assigneeId)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<TicketAssignmentResponseDto>.Success(new TicketAssignmentResponseDto
                    {
                        TicketId = ticket.Id,
                        TicketNumber = ticket.TicketNumber,
                        AssignedToId = ticket.AssignedToId,
                        AssigneeName = eligibility.AssigneeName,
                        AssignmentChanged = false,
                        AssignmentSource = null,
                        AssignmentReason = null,
                        AssignedAtUtc = null
                    });
                }

                var previousAssigneeId = ticket.AssignedToId;
                var now = DateTimeOffset.UtcNow;

                ticket.AssignedToId = assigneeId;
                ticket.UpdatedAtUtc = now;

                history = new TicketAssignmentHistory
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticket.Id,
                    PreviousAssigneeId = previousAssigneeId,
                    NewAssigneeId = assigneeId,
                    AssignedByUserId = adminUserId,
                    AssignmentSource = AssignmentSource.Manual,
                    AssignmentReason = normalizedReason,
                    AssignedAtUtc = now
                };

                _dbContext.TicketAssignmentHistories.Add(history);

                stagedNotifications = await StageAssignmentNotificationsAsync(
                    ticket,
                    assigneeId,
                    adminUserId,
                    now,
                    cancellationToken);

                _auditService.Record(
                    "Tickets",
                    "Assigned",
                    ticket.Id.ToString(),
                    ticket.TicketNumber,
                    $"Ticket assigned to assignee {assigneeId}.");

                await _dbContext.SaveChangesAsync(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Ticket {TicketId} manually assigned from {PreviousAssigneeId} to {NewAssigneeId} by admin {AdminUserId}.",
                    ticket.Id,
                    previousAssigneeId,
                    assigneeId,
                    adminUserId);

                committedTicketNumber = ticket.TicketNumber;
                committedRequesterId = ticket.RequesterId;
                isReassignment = previousAssigneeId.HasValue;
                responseDto = new TicketAssignmentResponseDto
                {
                    TicketId = ticket.Id,
                    TicketNumber = ticket.TicketNumber,
                    AssignedToId = ticket.AssignedToId,
                    AssigneeName = eligibility.AssigneeName,
                    AssignmentChanged = true,
                    AssignmentSource = AssignmentSource.Manual,
                    AssignmentReason = history.AssignmentReason,
                    AssignedAtUtc = history.AssignedAtUtc
                };
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                DetachAssignmentArtifacts(stagedNotifications, history, ticket);
                throw;
            }
        }

        await PostCommitEmailDispatcher.TryExecuteAsync(
            () => _emailService.SendTicketAssignedEmailAsync(
                ticketId,
                committedTicketNumber,
                [assigneeId, committedRequesterId],
                adminUserId,
                isReassignment,
                CancellationToken.None),
            _logger,
            isReassignment ? EmailTypes.TicketReassigned : EmailTypes.TicketAssigned,
            ticketId);

        return TicketOperationResult<TicketAssignmentResponseDto>.Success(responseDto);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketAssignmentResponseDto>> AssignTicketAutomaticallyAsync(
        Guid ticketId,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.NotFound("Ticket was not found.");
        }

        var (adminActive, adminRoles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            adminUserId,
            cancellationToken);
        if (!adminActive || !adminRoles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.Forbidden(
                "Only active administrators can trigger automatic assignment.");
        }

        Ticket? ticket = null;
        TicketAssignmentHistory? history = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        TicketAssignmentResponseDto responseDto;
        string committedTicketNumber;
        Guid committedAssigneeId;
        Guid committedRequesterId;
        bool isReassignment;

        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                await AcquireAssignmentLocksAsync(transaction, ticketId, cancellationToken);

                ticket = await _dbContext.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
                if (ticket is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return TicketOperationResult<TicketAssignmentResponseDto>.NotFound("Ticket was not found.");
                }

                var normalizedAssigneeRole = AppRoles.Assignee.ToUpperInvariant();
                var eligibleAssignees = await (
                    from m in _dbContext.AssigneeCategoryMappings.AsNoTracking()
                    join u in _dbContext.Users.AsNoTracking() on m.AssigneeId equals u.Id
                    join ur in _dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
                    join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
                    join a in _dbContext.AssigneeAvailabilities.AsNoTracking() on u.Id equals a.AssigneeId
                    where m.SubCategoryId == ticket.SubCategoryId
                          && u.IsActive
                          && r.NormalizedName == normalizedAssigneeRole
                          && a.IsAvailable
                    select new
                    {
                        u.Id,
                        Name = (u.FirstName + " " + u.LastName).Trim()
                    }
                ).Distinct().ToListAsync(cancellationToken);

                if (eligibleAssignees.Count == 0)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<TicketAssignmentResponseDto>.BadRequest(
                        "No eligible assignee is available for the ticket's subcategory.");
                }

                var eligibleIds = eligibleAssignees.Select(e => e.Id).ToList();
                var workloads = await _dbContext.Tickets
                    .AsNoTracking()
                    .Where(t => t.Id != ticket.Id
                                && t.AssignedToId.HasValue
                                && eligibleIds.Contains(t.AssignedToId.Value)
                                && t.Status != TicketStatus.Resolved)
                    .GroupBy(t => t.AssignedToId!.Value)
                    .Select(g => new { AssigneeId = g.Key, OpenCount = g.Count() })
                    .ToDictionaryAsync(x => x.AssigneeId, x => x.OpenCount, cancellationToken);

                var selected = eligibleAssignees
                    .Select(e => new
                    {
                        e.Id,
                        e.Name,
                        Workload = workloads.TryGetValue(e.Id, out var count) ? count : 0
                    })
                    .OrderBy(x => x.Workload)
                    .ThenBy(x => x.Id)
                    .First();

                if (ticket.AssignedToId == selected.Id)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<TicketAssignmentResponseDto>.Success(new TicketAssignmentResponseDto
                    {
                        TicketId = ticket.Id,
                        TicketNumber = ticket.TicketNumber,
                        AssignedToId = ticket.AssignedToId,
                        AssigneeName = selected.Name,
                        AssignmentChanged = false,
                        AssignmentSource = null,
                        AssignmentReason = null,
                        AssignedAtUtc = null
                    });
                }

                var previousAssigneeId = ticket.AssignedToId;
                var now = DateTimeOffset.UtcNow;

                ticket.AssignedToId = selected.Id;
                ticket.UpdatedAtUtc = now;

                history = new TicketAssignmentHistory
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticket.Id,
                    PreviousAssigneeId = previousAssigneeId,
                    NewAssigneeId = selected.Id,
                    AssignedByUserId = null,
                    AssignmentSource = AssignmentSource.Automatic,
                    AssignmentReason = $"Automatically assigned to lowest-workload eligible assignee (open workload: {selected.Workload}).",
                    AssignedAtUtc = now
                };

                _dbContext.TicketAssignmentHistories.Add(history);

                stagedNotifications = await StageAssignmentNotificationsAsync(
                    ticket,
                    selected.Id,
                    adminUserId,
                    now,
                    cancellationToken);

                _auditService.Record(
                    "Tickets",
                    "AutoAssigned",
                    ticket.Id.ToString(),
                    ticket.TicketNumber,
                    $"Ticket automatically assigned to assignee {selected.Id}.");

                await _dbContext.SaveChangesAsync(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Ticket {TicketId} automatically assigned from {PreviousAssigneeId} to {NewAssigneeId} (workload {Workload}).",
                    ticket.Id,
                    previousAssigneeId,
                    selected.Id,
                    selected.Workload);

                committedTicketNumber = ticket.TicketNumber;
                committedAssigneeId = selected.Id;
                committedRequesterId = ticket.RequesterId;
                isReassignment = previousAssigneeId.HasValue;
                responseDto = new TicketAssignmentResponseDto
                {
                    TicketId = ticket.Id,
                    TicketNumber = ticket.TicketNumber,
                    AssignedToId = ticket.AssignedToId,
                    AssigneeName = selected.Name,
                    AssignmentChanged = true,
                    AssignmentSource = AssignmentSource.Automatic,
                    AssignmentReason = history.AssignmentReason,
                    AssignedAtUtc = history.AssignedAtUtc
                };
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                DetachAssignmentArtifacts(stagedNotifications, history, ticket);
                throw;
            }
        }

        await PostCommitEmailDispatcher.TryExecuteAsync(
            () => _emailService.SendTicketAssignedEmailAsync(
                ticketId,
                committedTicketNumber,
                [committedAssigneeId, committedRequesterId],
                adminUserId,
                isReassignment,
                CancellationToken.None),
            _logger,
            isReassignment ? EmailTypes.TicketReassigned : EmailTypes.TicketAssigned,
            ticketId);

        return TicketOperationResult<TicketAssignmentResponseDto>.Success(responseDto);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketAssignmentResponseDto>> UnassignTicketAsync(
        Guid ticketId,
        Guid adminUserId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.NotFound("Ticket was not found.");
        }

        if (!TryNormalizeOptionalReason(reason, out var normalizedReason, out var reasonError))
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.BadRequest(reasonError!);
        }

        var (adminActive, adminRoles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            adminUserId,
            cancellationToken);
        if (!adminActive || !adminRoles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<TicketAssignmentResponseDto>.Forbidden(
                "Only active administrators can unassign tickets.");
        }

        Ticket? ticket = null;
        TicketAssignmentHistory? history = null;
        IReadOnlyList<Notification> stagedNotifications = [];
        TicketAssignmentResponseDto? responseDto = null;
        string committedTicketNumber = string.Empty;
        Guid committedRequesterId = Guid.Empty;
        Guid committedPreviousAssigneeId = Guid.Empty;
        await using (var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken))
        {
            try
            {
                await AcquireAssignmentLocksAsync(transaction, ticketId, cancellationToken);

                ticket = await _dbContext.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
                if (ticket is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    return TicketOperationResult<TicketAssignmentResponseDto>.NotFound("Ticket was not found.");
                }

                if (ticket.AssignedToId is null)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                    return TicketOperationResult<TicketAssignmentResponseDto>.Success(new TicketAssignmentResponseDto
                    {
                        TicketId = ticket.Id,
                        TicketNumber = ticket.TicketNumber,
                        AssignedToId = null,
                        AssigneeName = null,
                        AssignmentChanged = false,
                        AssignmentSource = null,
                        AssignmentReason = null,
                        AssignedAtUtc = null
                    });
                }

                var previousAssigneeId = ticket.AssignedToId;
                var now = DateTimeOffset.UtcNow;

                ticket.AssignedToId = null;
                ticket.UpdatedAtUtc = now;

                history = new TicketAssignmentHistory
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticket.Id,
                    PreviousAssigneeId = previousAssigneeId,
                    NewAssigneeId = null,
                    AssignedByUserId = adminUserId,
                    AssignmentSource = AssignmentSource.Manual,
                    AssignmentReason = normalizedReason,
                    AssignedAtUtc = now
                };

                _dbContext.TicketAssignmentHistories.Add(history);

                stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                    ticket.Id,
                    [ticket.RequesterId],
                    includeActiveAdmins: true,
                    excludedActorUserId: adminUserId,
                    title: "Ticket unassigned",
                    message: $"Ticket {ticket.TicketNumber} has been unassigned.",
                    notificationType: NotificationTypes.TicketUnassigned,
                    createdAtUtc: now,
                    cancellationToken);

                _auditService.Record(
                    "Tickets",
                    "Unassigned",
                    ticket.Id.ToString(),
                    ticket.TicketNumber,
                    "Ticket unassigned.");

                await _dbContext.SaveChangesAsync(cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Ticket {TicketId} unassigned from {PreviousAssigneeId} by admin {AdminUserId}.",
                    ticket.Id,
                    previousAssigneeId,
                    adminUserId);

                committedTicketNumber = ticket.TicketNumber;
                committedRequesterId = ticket.RequesterId;
                committedPreviousAssigneeId = previousAssigneeId.Value;
                responseDto = new TicketAssignmentResponseDto
                {
                    TicketId = ticket.Id,
                    TicketNumber = ticket.TicketNumber,
                    AssignedToId = null,
                    AssigneeName = null,
                    AssignmentChanged = true,
                    AssignmentSource = AssignmentSource.Manual,
                    AssignmentReason = history.AssignmentReason,
                    AssignedAtUtc = history.AssignedAtUtc
                };
            }
            catch (Exception)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                DetachAssignmentArtifacts(stagedNotifications, history, ticket);
                throw;
            }
        }

        await PostCommitEmailDispatcher.TryExecuteAsync(
            () => _emailService.SendTicketUnassignedEmailAsync(
                ticketId,
                committedTicketNumber,
                [committedPreviousAssigneeId, committedRequesterId],
                adminUserId,
                CancellationToken.None),
            _logger,
            EmailTypes.TicketUnassigned,
            ticketId);

        return TicketOperationResult<TicketAssignmentResponseDto>.Success(responseDto!);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<IReadOnlyList<TicketAssignmentHistoryDto>>> GetAssignmentHistoryAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<IReadOnlyList<TicketAssignmentHistoryDto>>.NotFound("Ticket was not found.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<IReadOnlyList<TicketAssignmentHistoryDto>>.NotFound("Ticket was not found.");
        }

        bool canViewHistory;
        if (roles.Contains(AppRoles.Admin))
        {
            canViewHistory = await _dbContext.Tickets
                .AsNoTracking()
                .AnyAsync(t => t.Id == ticketId, cancellationToken);
        }
        else if (roles.Contains(AppRoles.Assignee))
        {
            canViewHistory = await _dbContext.Tickets
                .AsNoTracking()
                .AnyAsync(t => t.Id == ticketId && t.AssignedToId == currentUserId, cancellationToken);
        }
        else
        {
            canViewHistory = false;
        }

        // A requester does not read staff assignment notes on their own ticket, whatever other roles they hold.
        if (canViewHistory)
        {
            canViewHistory = !await _dbContext.Tickets
                .AsNoTracking()
                .AnyAsync(t => t.Id == ticketId && t.RequesterId == currentUserId, cancellationToken);
        }

        if (!canViewHistory)
        {
            return TicketOperationResult<IReadOnlyList<TicketAssignmentHistoryDto>>.NotFound("Ticket was not found.");
        }

        var history = await _dbContext.TicketAssignmentHistories
            .AsNoTracking()
            .Where(h => h.TicketId == ticketId)
            .OrderBy(h => h.AssignedAtUtc)
            .ThenBy(h => h.Id)
            .Select(h => new TicketAssignmentHistoryDto
            {
                Id = h.Id,
                TicketId = h.TicketId,
                PreviousAssigneeId = h.PreviousAssigneeId,
                PreviousAssigneeName = h.PreviousAssignee != null
                    ? (h.PreviousAssignee.FirstName + " " + h.PreviousAssignee.LastName).Trim()
                    : null,
                NewAssigneeId = h.NewAssigneeId,
                NewAssigneeName = h.NewAssignee != null
                    ? (h.NewAssignee.FirstName + " " + h.NewAssignee.LastName).Trim()
                    : null,
                AssignedByUserId = h.AssignedByUserId,
                AssignedByName = h.AssignedByUser != null
                    ? (h.AssignedByUser.FirstName + " " + h.AssignedByUser.LastName).Trim()
                    : null,
                AssignmentSource = h.AssignmentSource,
                AssignmentReason = h.AssignmentReason,
                AssignedAtUtc = h.AssignedAtUtc
            })
            .ToListAsync(cancellationToken);

        return TicketOperationResult<IReadOnlyList<TicketAssignmentHistoryDto>>.Success(history);
    }

    /// <summary>
    /// Acquires transaction-owned assignment locks in canonical order:
    /// 1. HelpDesk_AutoAssignment (coordinating workload and eligibility across all mutations)
    /// 2. HelpDesk_TicketAssignment:{ticketId} (serializing per-ticket state and history writes)
    /// </summary>
    private async Task AcquireAssignmentLocksAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        Guid ticketId,
        CancellationToken cancellationToken)
    {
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
    }

    private async Task<(bool IsEligible, string? AssigneeName, string? ErrorMessage)> ValidateManualAssigneeEligibilityAsync(
        Guid assigneeId,
        Guid subCategoryId,
        CancellationToken cancellationToken)
    {
        var (isActive, roles, assigneeName) = await TicketService.GetServerSideUserAccessWithNameAsync(
            _dbContext,
            assigneeId,
            cancellationToken);

        if (!isActive)
        {
            return (false, null, "Target assignee was not found or is inactive.");
        }

        if (!roles.Contains(AppRoles.Assignee))
        {
            return (false, null, "Target user does not have the Assignee role.");
        }

        var isMapped = await _dbContext.AssigneeCategoryMappings
            .AsNoTracking()
            .AnyAsync(m => m.AssigneeId == assigneeId && m.SubCategoryId == subCategoryId, cancellationToken);

        if (!isMapped)
        {
            return (false, null, "Target assignee is not mapped to the ticket's subcategory.");
        }

        var isAvailable = await _dbContext.AssigneeAvailabilities
            .AsNoTracking()
            .Where(a => a.AssigneeId == assigneeId)
            .Select(a => (bool?)a.IsAvailable)
            .FirstOrDefaultAsync(cancellationToken);

        if (isAvailable != true)
        {
            return (false, null, "Target assignee is not currently available.");
        }

        return (true, assigneeName, null);
    }

    private async Task<IReadOnlyList<Notification>> StageAssignmentNotificationsAsync(
        Ticket ticket,
        Guid newAssigneeId,
        Guid actorUserId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        var staged = new List<Notification>();

        var assigneeNotifications = await _notificationService.StageTicketNotificationsAsync(
            ticket.Id,
            [newAssigneeId],
            includeActiveAdmins: false,
            excludedActorUserId: actorUserId,
            title: "Ticket assigned",
            message: $"Ticket {ticket.TicketNumber} has been assigned to you.",
            notificationType: NotificationTypes.TicketAssigned,
            createdAtUtc: utcNow,
            cancellationToken);
        staged.AddRange(assigneeNotifications);

        if (ticket.RequesterId != newAssigneeId)
        {
            var requesterNotifications = await _notificationService.StageTicketNotificationsAsync(
                ticket.Id,
                [ticket.RequesterId],
                includeActiveAdmins: false,
                excludedActorUserId: actorUserId,
                title: "Ticket assigned",
                message: $"Ticket {ticket.TicketNumber} has been assigned.",
                notificationType: NotificationTypes.TicketAssigned,
                createdAtUtc: utcNow,
                cancellationToken);
            staged.AddRange(requesterNotifications);
        }

        return staged;
    }

    private void DetachAssignmentArtifacts(
        IReadOnlyList<Notification> notifications,
        TicketAssignmentHistory? history,
        Ticket? ticket)
    {
        foreach (var notification in notifications)
        {
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, notification);
        }

        SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, history, ticket);
    }

    private static bool TryNormalizeOptionalReason(
        string? rawReason,
        out string? normalizedReason,
        out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(rawReason))
        {
            normalizedReason = null;
            errorMessage = null;
            return true;
        }

        var trimmed = rawReason.Trim();
        if (trimmed.Length > 500)
        {
            normalizedReason = null;
            errorMessage = "Assignment reason must not exceed 500 characters.";
            return false;
        }

        normalizedReason = trimmed;
        errorMessage = null;
        return true;
    }
}
