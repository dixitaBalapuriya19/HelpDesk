using System.Data;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HelpDesk.API.Services.Background;

/// <summary>
/// Claims due <see cref="EmailOutboxItem"/> records safely and dispatches them with bounded concurrency
/// and exponential backoff while preserving <see cref="EmailLog"/> audit semantics.
/// </summary>
public sealed class EmailOutboxProcessor
{
    public const int DefaultBatchSize = 10;
    public const int DefaultMaxConcurrency = 3;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISmtpEmailSender _smtpSender;
    private readonly EmailOptions _options;
    private readonly ILogger<EmailOutboxProcessor> _logger;

    public EmailOutboxProcessor(
        IServiceScopeFactory scopeFactory,
        ISmtpEmailSender smtpSender,
        IOptions<EmailOptions> options,
        ILogger<EmailOutboxProcessor> logger)
    {
        _scopeFactory = scopeFactory;
        _smtpSender = smtpSender;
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

    private async Task<List<EmailOutboxItem>> ClaimDueBatchAsync(CancellationToken cancellationToken)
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
                "HelpDesk_EmailOutboxClaim",
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var dueItems = await dbContext.EmailOutboxItems
                .Where(o =>
                    (o.Status == EmailOutboxStatus.Pending &&
                     o.NextAttemptAtUtc <= now &&
                     (!o.LockedUntilUtc.HasValue || o.LockedUntilUtc.Value <= now)) ||
                    (o.Status == EmailOutboxStatus.Processing &&
                     o.LockedUntilUtc.HasValue &&
                     o.LockedUntilUtc.Value <= now))
                .OrderBy(o => o.NextAttemptAtUtc)
                .ThenBy(o => o.CreatedAtUtc)
                .ThenBy(o => o.Id)
                .Take(DefaultBatchSize)
                .ToListAsync(cancellationToken);

            if (dueItems.Count == 0)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return [];
            }

            foreach (var item in dueItems)
            {
                item.Status = EmailOutboxStatus.Processing;
                item.LockToken = lockToken;
                item.LockedUntilUtc = lockedUntil;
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
        EmailOutboxItem claimedItem,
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
        EmailOutboxItem claimedItem,
        CancellationToken cancellationToken)
    {
        var maxRetries = Math.Clamp(_options.MaxRetries, 0, EmailOptions.MaxSupportedRetries);
        var maxAttempts = 1 + maxRetries;
        var attemptTimeoutMs = Math.Clamp(_options.TimeoutMs, 1_000, EmailOptions.MaxSupportedTimeoutMs);
        var baseRetryDelayMs = Math.Clamp(_options.RetryDelayMs, 0, EmailOptions.MaxSupportedRetryDelayMs);

        MimeMessage message;
        try
        {
            var template = EmailTemplateBuilder.Build(
                claimedItem.EmailType,
                claimedItem.RecipientDisplayName,
                claimedItem.TicketNumber,
                claimedItem.NewTicketStatus);

            message = EmailService.BuildMimeMessage(
                _options,
                claimedItem.RecipientEmail,
                claimedItem.RecipientDisplayName,
                template);
        }
        catch (Exception ex)
        {
            var sanitized = EmailService.SanitizeErrorMessage(_options, ex);
            await MarkFailedAsync(claimedItem, claimedItem.AttemptCount, DateTimeOffset.UtcNow, sanitized);
            return;
        }

        var attemptTime = DateTimeOffset.UtcNow;
        var nextAttemptCount = claimedItem.AttemptCount + 1;

        try
        {
            using var timeoutCts = new CancellationTokenSource(attemptTimeoutMs);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            await _smtpSender.SendAsync(message, linkedCts.Token);

            await MarkSentAsync(claimedItem, nextAttemptCount, attemptTime, DateTimeOffset.UtcNow);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await ReleaseForShutdownAsync(claimedItem);
        }
        catch (Exception ex)
        {
            var sanitized = ex is OperationCanceledException
                ? "SMTP delivery attempt timed out."
                : EmailService.SanitizeErrorMessage(_options, ex);

            if (nextAttemptCount >= maxAttempts)
            {
                await MarkFailedAsync(claimedItem, nextAttemptCount, attemptTime, sanitized);
            }
            else
            {
                var delayMs = ComputeBackoffDelayMs(nextAttemptCount, baseRetryDelayMs);
                await ScheduleRetryAsync(
                    claimedItem,
                    nextAttemptCount,
                    attemptTime,
                    attemptTime.AddMilliseconds(delayMs),
                    sanitized);
            }
        }
    }

    private async Task MarkSentAsync(
        EmailOutboxItem claimedItem,
        int attemptCount,
        DateTimeOffset attemptTime,
        DateTimeOffset sentAtUtc)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var item = await dbContext.EmailOutboxItems.FirstOrDefaultAsync(
            o => o.Id == claimedItem.Id && o.LockToken == claimedItem.LockToken && o.Status == EmailOutboxStatus.Processing,
            CancellationToken.None);

        if (item is null)
        {
            return;
        }

        item.Status = EmailOutboxStatus.Sent;
        item.AttemptCount = attemptCount;
        item.ProcessedAtUtc = sentAtUtc;
        item.LockedUntilUtc = null;
        item.LockToken = null;
        item.LastError = null;

        var log = await dbContext.EmailLogs.FirstOrDefaultAsync(e => e.Id == item.EmailLogId, CancellationToken.None);
        if (log is not null)
        {
            log.Status = EmailStatus.Sent;
            log.AttemptCount = attemptCount;
            log.LastAttemptAtUtc = attemptTime;
            log.SentAtUtc = sentAtUtc;
            log.ErrorMessage = null;
        }

        await dbContext.SaveChangesAsync(CancellationToken.None);
    }

    private async Task ScheduleRetryAsync(
        EmailOutboxItem claimedItem,
        int attemptCount,
        DateTimeOffset attemptTime,
        DateTimeOffset nextAttemptAtUtc,
        string sanitizedError)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var item = await dbContext.EmailOutboxItems.FirstOrDefaultAsync(
            o => o.Id == claimedItem.Id && o.LockToken == claimedItem.LockToken && o.Status == EmailOutboxStatus.Processing,
            CancellationToken.None);

        if (item is null)
        {
            return;
        }

        item.Status = EmailOutboxStatus.Pending;
        item.AttemptCount = attemptCount;
        item.NextAttemptAtUtc = nextAttemptAtUtc;
        item.LockedUntilUtc = null;
        item.LockToken = null;
        item.LastError = sanitizedError;

        var log = await dbContext.EmailLogs.FirstOrDefaultAsync(e => e.Id == item.EmailLogId, CancellationToken.None);
        if (log is not null)
        {
            log.AttemptCount = attemptCount;
            log.LastAttemptAtUtc = attemptTime;
            log.ErrorMessage = sanitizedError;
        }

        await dbContext.SaveChangesAsync(CancellationToken.None);
    }

    private async Task MarkFailedAsync(
        EmailOutboxItem claimedItem,
        int attemptCount,
        DateTimeOffset attemptTime,
        string sanitizedError)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var item = await dbContext.EmailOutboxItems.FirstOrDefaultAsync(
            o => o.Id == claimedItem.Id && o.LockToken == claimedItem.LockToken && o.Status == EmailOutboxStatus.Processing,
            CancellationToken.None);

        if (item is null)
        {
            return;
        }

        item.Status = EmailOutboxStatus.Failed;
        item.AttemptCount = attemptCount;
        item.ProcessedAtUtc = attemptTime;
        item.LockedUntilUtc = null;
        item.LockToken = null;
        item.LastError = sanitizedError;

        var log = await dbContext.EmailLogs.FirstOrDefaultAsync(e => e.Id == item.EmailLogId, CancellationToken.None);
        if (log is not null)
        {
            log.Status = EmailStatus.Failed;
            log.AttemptCount = attemptCount;
            log.LastAttemptAtUtc = attemptTime;
            log.SentAtUtc = null;
            log.ErrorMessage = sanitizedError;
        }

        await dbContext.SaveChangesAsync(CancellationToken.None);
    }

    private async Task ReleaseForShutdownAsync(EmailOutboxItem claimedItem)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

            var item = await dbContext.EmailOutboxItems.FirstOrDefaultAsync(
                o => o.Id == claimedItem.Id && o.LockToken == claimedItem.LockToken && o.Status == EmailOutboxStatus.Processing,
                CancellationToken.None);

            if (item is null)
            {
                return;
            }

            item.Status = EmailOutboxStatus.Pending;
            item.LockedUntilUtc = null;
            item.LockToken = null;
            await dbContext.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Failed to release EmailOutboxItem {OutboxId} during shutdown with {ExceptionType}.",
                claimedItem.Id,
                ex.GetType().Name);
        }
    }

    internal static int ComputeBackoffDelayMs(int attemptCount, int baseDelayMs)
    {
        if (baseDelayMs <= 0)
        {
            return 0;
        }

        var scaled = baseDelayMs * Math.Pow(2, Math.Max(0, attemptCount - 1));
        return (int)Math.Min(EmailOptions.MaxSupportedRetryDelayMs, scaled);
    }
}
