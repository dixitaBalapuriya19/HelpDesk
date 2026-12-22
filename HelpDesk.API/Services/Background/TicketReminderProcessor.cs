using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Services.Background;

/// <summary>
/// Sends inactivity reminders for open tickets and for pending approvals.
/// <para>
/// Duplicate prevention: each reminder is claimed with a conditional UPDATE that only succeeds when
/// the stored "last reminded" timestamp is older than the current inactivity cutoff. The claim and the
/// notification insert share one transaction, so a failed notification releases the claim and the
/// reminder is retried on the next pass. Because the claim is atomic in SQL Server, running several
/// API instances at once cannot send the same reminder twice.
/// </para>
/// <para>
/// Failure isolation: each candidate runs on its own. A candidate that fails is rolled back, its tracked
/// changes are discarded, a warning is logged (exception type only), and the pass continues with the next
/// candidate. A permanently failing candidate therefore cannot block the others in its batch.
/// </para>
/// </summary>
public sealed class TicketReminderProcessor
{
    /// <summary>Statuses where the assignee is expected to act next. Resolved and closed work is excluded.</summary>
    internal static readonly TicketStatus[] AssigneeActionStatuses =
    [
        TicketStatus.New,
        TicketStatus.InProgress,
        TicketStatus.Blocked,
        TicketStatus.Reopened
    ];

    private readonly HelpDeskDbContext _dbContext;
    private readonly INotificationService _notificationService;
    private readonly IOptions<TicketReminderOptions> _options;
    private readonly ILogger<TicketReminderProcessor> _logger;

    public TicketReminderProcessor(
        HelpDeskDbContext dbContext,
        INotificationService notificationService,
        IOptions<TicketReminderOptions> options,
        ILogger<TicketReminderProcessor> logger)
    {
        _dbContext = dbContext;
        _notificationService = notificationService;
        _options = options;
        _logger = logger;
    }

    /// <summary>Runs one reminder pass. Returns how many reminders were sent in this pass.</summary>
    public async Task<TicketReminderRunResult> ProcessDueRemindersAsync(
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var settings = _options.Value;
        if (!settings.Enabled)
        {
            return new TicketReminderRunResult(0, 0);
        }

        var assigneeReminders = await RemindStaleAssigneesAsync(settings, nowUtc, cancellationToken);
        var approvalReminders = await RemindPendingApprovalsAsync(settings, nowUtc, cancellationToken);
        return new TicketReminderRunResult(assigneeReminders, approvalReminders);
    }

    private sealed record AssigneeCandidate(Guid TicketId, string TicketNumber, Guid AssigneeId);

    private sealed record ApprovalCandidate(Guid ApprovalId, Guid TicketId, string TicketNumber);

    private async Task<int> RemindStaleAssigneesAsync(
        TicketReminderOptions settings,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var cutoff = nowUtc.AddHours(-settings.AssigneeInactivityHours);

        var candidates = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.AssignedToId != null
                        && AssigneeActionStatuses.Contains(t.Status)
                        && (t.UpdatedAtUtc ?? t.CreatedAtUtc) <= cutoff
                        && (t.LastAssigneeReminderAtUtc == null || t.LastAssigneeReminderAtUtc <= cutoff))
            .OrderBy(t => t.Id)
            .Take(settings.BatchSize)
            .Select(t => new AssigneeCandidate(t.Id, t.TicketNumber, t.AssignedToId!.Value))
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var candidate in candidates)
        {
            if (await RunCandidateAsync(
                    candidate.TicketId,
                    "ticket",
                    ct => RemindAssigneeAsync(candidate, settings, nowUtc, cutoff, ct),
                    cancellationToken))
            {
                sent++;
            }
        }

        return sent;
    }

    private async Task<bool> RemindAssigneeAsync(
        AssigneeCandidate candidate,
        TicketReminderOptions settings,
        DateTimeOffset nowUtc,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var claimed = await _dbContext.Tickets
            .Where(t => t.Id == candidate.TicketId
                        && t.AssignedToId == candidate.AssigneeId
                        && (t.LastAssigneeReminderAtUtc == null || t.LastAssigneeReminderAtUtc <= cutoff))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(t => t.LastAssigneeReminderAtUtc, nowUtc),
                cancellationToken);

        if (claimed == 0)
        {
            // Another pass (or instance) already reminded this ticket in the current window.
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await _notificationService.StageUserNotificationAsync(
            candidate.AssigneeId,
            Guid.Empty,
            title: "Ticket needs attention",
            message: $"Ticket {candidate.TicketNumber} has had no updates for {settings.AssigneeInactivityHours} hours.",
            notificationType: NotificationTypes.TicketAttentionReminder,
            createdAtUtc: nowUtc,
            cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<int> RemindPendingApprovalsAsync(
        TicketReminderOptions settings,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var cutoff = nowUtc.AddHours(-settings.ApprovalPendingHours);

        var candidates = await (
                from approval in _dbContext.Approvals.AsNoTracking()
                join ticket in _dbContext.Tickets.AsNoTracking() on approval.TicketId equals ticket.Id
                where approval.ApprovalStatus == ApprovalStatus.Pending
                      && approval.RequestedAtUtc <= cutoff
                      && (approval.LastReminderAtUtc == null || approval.LastReminderAtUtc <= cutoff)
                orderby approval.Id
                select new ApprovalCandidate(approval.Id, approval.TicketId, ticket.TicketNumber))
            .Take(settings.BatchSize)
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var candidate in candidates)
        {
            if (await RunCandidateAsync(
                    candidate.ApprovalId,
                    "approval",
                    ct => RemindApprovalAsync(candidate, settings, nowUtc, cutoff, ct),
                    cancellationToken))
            {
                sent++;
            }
        }

        return sent;
    }

    private async Task<bool> RemindApprovalAsync(
        ApprovalCandidate candidate,
        TicketReminderOptions settings,
        DateTimeOffset nowUtc,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var claimed = await _dbContext.Approvals
            .Where(a => a.Id == candidate.ApprovalId
                        && a.ApprovalStatus == ApprovalStatus.Pending
                        && (a.LastReminderAtUtc == null || a.LastReminderAtUtc <= cutoff))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(a => a.LastReminderAtUtc, nowUtc),
                cancellationToken);

        if (claimed == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await _notificationService.StageTicketNotificationsAsync(
            candidate.TicketId,
            Array.Empty<Guid>(),
            includeActiveAdmins: true,
            excludedActorUserId: Guid.Empty,
            title: "Approval still pending",
            message: $"Approval for ticket {candidate.TicketNumber} has been pending for {settings.ApprovalPendingHours} hours.",
            notificationType: NotificationTypes.ApprovalReminder,
            createdAtUtc: nowUtc,
            cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Runs one candidate's claim-and-notify unit. The unit's own transaction is disposed without a commit
    /// when it throws, which rolls the claim back so the reminder is retried on a later pass. Cancellation
    /// propagates; every other failure is isolated to this candidate.
    /// </summary>
    private async Task<bool> RunCandidateAsync(
        Guid itemId,
        string itemKind,
        Func<CancellationToken, Task<bool>> unit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            return await unit(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Discard anything staged for this candidate so it cannot leak into the next candidate's SaveChanges.
            _dbContext.ChangeTracker.Clear();
            _logger.LogWarning(
                "Ticket reminder for {ItemKind} {ItemId} failed with {ExceptionType}; it will be retried on a later pass.",
                itemKind,
                itemId,
                ex.GetType().Name);
            return false;
        }
    }
}

/// <summary>Counts of reminders sent in one pass.</summary>
public readonly record struct TicketReminderRunResult(int AssigneeReminders, int ApprovalReminders);
