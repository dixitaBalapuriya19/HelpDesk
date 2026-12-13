using System.Data;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Services.Background;

/// <summary>
/// Claims due durable <see cref="AiPriorityWorkItem"/> records safely using SQL Server application locks
/// and leases, then invokes <see cref="IAiTicketService"/> with bounded concurrency and retries.
/// </summary>
public sealed class AiPriorityWorkProcessor
{
    public const int DefaultBatchSize = 10;
    public const int DefaultMaxConcurrency = 3;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AiOptions _options;
    private readonly ILogger<AiPriorityWorkProcessor> _logger;

    public AiPriorityWorkProcessor(
        IServiceScopeFactory scopeFactory,
        IOptions<AiOptions> options,
        ILogger<AiPriorityWorkProcessor> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<int> ProcessDueBatchAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return 0;
        }

        var claimed = await ClaimDueBatchAsync(cancellationToken);
        if (claimed.Count == 0)
        {
            return 0;
        }

        using var concurrencyGate = new SemaphoreSlim(DefaultMaxConcurrency, DefaultMaxConcurrency);
        var tasks = claimed.Select(item => ProcessClaimedItemWithGateAsync(item, concurrencyGate, cancellationToken));
        await Task.WhenAll(tasks);

        return claimed.Count;
    }

    private async Task<List<AiPriorityWorkItem>> ClaimDueBatchAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var lockToken = Guid.NewGuid();
        var lockedUntil = now.Add(LeaseDuration);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                dbContext,
                transaction,
                "HelpDesk_AiPriorityWorkClaim",
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var dueItems = await dbContext.AiPriorityWorkItems
                .Where(w =>
                    (w.Status == AiPriorityWorkStatus.Pending &&
                     w.NextAttemptAtUtc <= now &&
                     (!w.LockedUntilUtc.HasValue || w.LockedUntilUtc.Value <= now)) ||
                    (w.Status == AiPriorityWorkStatus.Processing &&
                     w.LockedUntilUtc.HasValue &&
                     w.LockedUntilUtc.Value <= now))
                .OrderBy(w => w.NextAttemptAtUtc)
                .ThenBy(w => w.CreatedAtUtc)
                .ThenBy(w => w.Id)
                .Take(DefaultBatchSize)
                .ToListAsync(cancellationToken);

            if (dueItems.Count == 0)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return [];
            }

            foreach (var item in dueItems)
            {
                item.Status = AiPriorityWorkStatus.Processing;
                item.LockToken = lockToken;
                item.LockedUntilUtc = lockedUntil;
                item.UpdatedAtUtc = now;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return dueItems;
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            throw;
        }
    }

    private async Task ProcessClaimedItemWithGateAsync(
        AiPriorityWorkItem claimedItem,
        SemaphoreSlim gate,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await ProcessClaimedItemAsync(claimedItem, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ProcessClaimedItemAsync(
        AiPriorityWorkItem claimedItem,
        CancellationToken cancellationToken)
    {
        var maxRetries = Math.Clamp(_options.MaxRetries, 0, AiOptions.MaxSupportedRetries);
        var maxAttempts = 1 + maxRetries;
        var baseDelayMs = Math.Clamp(_options.RetryBaseDelayMs, 0, AiOptions.MaxSupportedRetryDelayMs);
        var maxDelayMs = Math.Clamp(_options.RetryMaxDelayMs, baseDelayMs, AiOptions.MaxSupportedRetryDelayMs);

        var attemptTime = DateTimeOffset.UtcNow;
        var nextAttemptCount = claimedItem.AttemptCount + 1;

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var aiTicketService = scope.ServiceProvider.GetRequiredService<IAiTicketService>();
            var outcome = await aiTicketService.ProcessPriorityRecommendationWorkAsync(
                claimedItem.TicketId,
                cancellationToken);

            if (outcome.Completed)
            {
                await MarkCompletedAsync(claimedItem, nextAttemptCount, DateTimeOffset.UtcNow);
                return;
            }

            var sanitizedError = outcome.SanitizedError ?? "AI priority recommendation failed.";
            if (nextAttemptCount >= maxAttempts)
            {
                await MarkFailedAsync(claimedItem, nextAttemptCount, DateTimeOffset.UtcNow, sanitizedError);
            }
            else
            {
                var delayMs = ComputeBackoffDelayMs(nextAttemptCount, baseDelayMs, maxDelayMs);
                await ScheduleRetryAsync(
                    claimedItem,
                    nextAttemptCount,
                    attemptTime.AddMilliseconds(delayMs),
                    sanitizedError);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await ReleaseForShutdownAsync(claimedItem);
        }
        catch (Exception ex)
        {
            var sanitized = ex.GetType().Name;
            _logger.LogWarning(
                "AI priority work item {WorkItemId} for ticket {TicketId} failed with {ExceptionType}.",
                claimedItem.Id,
                claimedItem.TicketId,
                sanitized);

            if (nextAttemptCount >= maxAttempts)
            {
                await MarkFailedAsync(claimedItem, nextAttemptCount, DateTimeOffset.UtcNow, sanitized);
            }
            else
            {
                var delayMs = ComputeBackoffDelayMs(nextAttemptCount, baseDelayMs, maxDelayMs);
                await ScheduleRetryAsync(
                    claimedItem,
                    nextAttemptCount,
                    attemptTime.AddMilliseconds(delayMs),
                    sanitized);
            }
        }
    }

    private async Task MarkCompletedAsync(
        AiPriorityWorkItem claimedItem,
        int attemptCount,
        DateTimeOffset completedAtUtc)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var item = await dbContext.AiPriorityWorkItems.FirstOrDefaultAsync(
            w => w.Id == claimedItem.Id && w.LockToken == claimedItem.LockToken && w.Status == AiPriorityWorkStatus.Processing,
            CancellationToken.None);

        if (item is null)
        {
            return;
        }

        item.Status = AiPriorityWorkStatus.Completed;
        item.AttemptCount = attemptCount;
        item.UpdatedAtUtc = completedAtUtc;
        item.ProcessedAtUtc = completedAtUtc;
        item.LockedUntilUtc = null;
        item.LockToken = null;
        item.LastError = null;

        await dbContext.SaveChangesAsync(CancellationToken.None);
    }

    private async Task ScheduleRetryAsync(
        AiPriorityWorkItem claimedItem,
        int attemptCount,
        DateTimeOffset nextAttemptAtUtc,
        string sanitizedError)
    {
        var now = DateTimeOffset.UtcNow;
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var item = await dbContext.AiPriorityWorkItems.FirstOrDefaultAsync(
            w => w.Id == claimedItem.Id && w.LockToken == claimedItem.LockToken && w.Status == AiPriorityWorkStatus.Processing,
            CancellationToken.None);

        if (item is null)
        {
            return;
        }

        item.Status = AiPriorityWorkStatus.Pending;
        item.AttemptCount = attemptCount;
        item.NextAttemptAtUtc = nextAttemptAtUtc;
        item.UpdatedAtUtc = now;
        item.LockedUntilUtc = null;
        item.LockToken = null;
        item.LastError = sanitizedError;

        await dbContext.SaveChangesAsync(CancellationToken.None);
    }

    private async Task MarkFailedAsync(
        AiPriorityWorkItem claimedItem,
        int attemptCount,
        DateTimeOffset failedAtUtc,
        string sanitizedError)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var item = await dbContext.AiPriorityWorkItems.FirstOrDefaultAsync(
            w => w.Id == claimedItem.Id && w.LockToken == claimedItem.LockToken && w.Status == AiPriorityWorkStatus.Processing,
            CancellationToken.None);

        if (item is null)
        {
            return;
        }

        item.Status = AiPriorityWorkStatus.Failed;
        item.AttemptCount = attemptCount;
        item.UpdatedAtUtc = failedAtUtc;
        item.ProcessedAtUtc = failedAtUtc;
        item.LockedUntilUtc = null;
        item.LockToken = null;
        item.LastError = sanitizedError;

        await dbContext.SaveChangesAsync(CancellationToken.None);
    }

    private async Task ReleaseForShutdownAsync(AiPriorityWorkItem claimedItem)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

            var item = await dbContext.AiPriorityWorkItems.FirstOrDefaultAsync(
                w => w.Id == claimedItem.Id && w.LockToken == claimedItem.LockToken && w.Status == AiPriorityWorkStatus.Processing,
                CancellationToken.None);

            if (item is null)
            {
                return;
            }

            item.Status = AiPriorityWorkStatus.Pending;
            item.UpdatedAtUtc = DateTimeOffset.UtcNow;
            item.LockedUntilUtc = null;
            item.LockToken = null;
            await dbContext.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Failed to release AiPriorityWorkItem {WorkItemId} during shutdown with {ExceptionType}.",
                claimedItem.Id,
                ex.GetType().Name);
        }
    }

    internal static int ComputeBackoffDelayMs(int attemptCount, int baseDelayMs, int maxDelayMs)
    {
        if (baseDelayMs <= 0)
        {
            return 0;
        }

        var scaled = baseDelayMs * Math.Pow(2, Math.Max(0, attemptCount - 1));
        return (int)Math.Min(maxDelayMs, scaled);
    }
}
