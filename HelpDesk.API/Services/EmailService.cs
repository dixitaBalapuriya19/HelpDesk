using System.Net.Mail;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Background;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements safe, post-commit transactional email dispatch with isolated EmailLog persistence and bounded retries.
/// </summary>
public sealed class EmailService : IEmailService
{
    private const int MaxRecipientEmailLength = 320;
    private const int MaxSanitizedErrorLength = 500;

    private sealed record ResolvedRecipient(
        Guid UserId,
        string Email,
        string DisplayName);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ISmtpEmailSender _smtpSender;
    private readonly EmailOptions _options;
    private readonly ILogger<EmailService> _logger;
    private readonly IEmailOutboxSignal? _outboxSignal;

    public EmailService(
        IServiceScopeFactory scopeFactory,
        ISmtpEmailSender smtpSender,
        IOptions<EmailOptions> options,
        ILogger<EmailService> logger,
        IEmailOutboxSignal? outboxSignal = null)
    {
        _scopeFactory = scopeFactory;
        _smtpSender = smtpSender;
        _options = options.Value;
        _logger = logger;
        _outboxSignal = outboxSignal;
    }

    /// <inheritdoc />
    public async Task SendTicketCreatedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        Guid? requesterUserId,
        CancellationToken cancellationToken = default,
        Guid? creatorUserId = null)
    {
        if (!_options.Enabled || ticketId == Guid.Empty)
        {
            return;
        }

        try
        {
            var requesterRecipients = requesterUserId.HasValue && requesterUserId.Value != Guid.Empty
                ? await ResolveUsersAsync(
                    [requesterUserId.Value],
                    excludedUserIds: new HashSet<Guid>(),
                    requireActive: true,
                    cancellationToken)
                : [];

            var excludedAdminIds = BuildExcludedSet(requesterUserId, creatorUserId);
            var adminRecipients = await ResolveActiveAdminsAsync(excludedAdminIds, cancellationToken);
            var recipients = MergeUniqueRecipients(requesterRecipients, adminRecipients);
            if (recipients.Count == 0)
            {
                return;
            }

            await DispatchToRecipientsAsync(
                ticketId,
                ticketNumber,
                EmailTypes.TicketCreated,
                newTicketStatus: null,
                recipients,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Unhandled error dispatching {EmailType} email for ticket {TicketId}. Error={SanitizedError}.",
                EmailTypes.TicketCreated,
                ticketId,
                SanitizeErrorMessage(ex));
        }
    }

    /// <inheritdoc />
    public Task SendTicketAssignedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        bool isReassignment,
        CancellationToken cancellationToken = default) =>
        SendToResolvedUsersAsync(
            ticketId,
            ticketNumber,
            isReassignment ? EmailTypes.TicketReassigned : EmailTypes.TicketAssigned,
            newTicketStatus: null,
            recipientUserIds,
            BuildExcludedSet(excludedActorUserId),
            requireActiveRecipient: true,
            cancellationToken);

    /// <inheritdoc />
    public Task SendTicketUnassignedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default) =>
        SendToResolvedUsersAsync(
            ticketId,
            ticketNumber,
            EmailTypes.TicketUnassigned,
            newTicketStatus: null,
            recipientUserIds,
            BuildExcludedSet(excludedActorUserId),
            requireActiveRecipient: false,
            cancellationToken);

    /// <inheritdoc />
    public Task SendTicketStatusChangedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        TicketStatus newStatus,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default) =>
        SendToResolvedUsersAsync(
            ticketId,
            ticketNumber,
            EmailTypes.TicketStatusChanged,
            newTicketStatus: newStatus,
            recipientUserIds,
            BuildExcludedSet(excludedActorUserId),
            requireActiveRecipient: true,
            cancellationToken);

    /// <inheritdoc />
    public Task SendPublicCommentAddedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default) =>
        SendToResolvedUsersAsync(
            ticketId,
            ticketNumber,
            EmailTypes.PublicCommentAdded,
            newTicketStatus: null,
            recipientUserIds,
            BuildExcludedSet(excludedActorUserId),
            requireActiveRecipient: true,
            cancellationToken);

    /// <inheritdoc />
    public async Task SendApprovalRequestedEmailAsync(
        Guid ticketId,
        string ticketNumber,
        Guid? excludedActorUserId,
        Guid requesterId,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || ticketId == Guid.Empty)
        {
            return;
        }

        try
        {
            var excludedIds = BuildExcludedSet(excludedActorUserId, requesterId);
            var recipients = await ResolveActiveAdminsAsync(excludedIds, cancellationToken);
            if (recipients.Count == 0)
            {
                return;
            }

            await DispatchToRecipientsAsync(
                ticketId,
                ticketNumber,
                EmailTypes.ApprovalRequested,
                newTicketStatus: null,
                recipients,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Unhandled error dispatching {EmailType} email for ticket {TicketId}. Error={SanitizedError}.",
                EmailTypes.ApprovalRequested,
                ticketId,
                SanitizeErrorMessage(ex));
        }
    }

    /// <inheritdoc />
    public Task SendApprovalDecisionEmailAsync(
        Guid ticketId,
        string ticketNumber,
        bool approved,
        IReadOnlyCollection<Guid> recipientUserIds,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default) =>
        SendToResolvedUsersAsync(
            ticketId,
            ticketNumber,
            approved ? EmailTypes.ApprovalApproved : EmailTypes.ApprovalRejected,
            newTicketStatus: null,
            recipientUserIds,
            BuildExcludedSet(excludedActorUserId),
            requireActiveRecipient: true,
            cancellationToken);

    /// <inheritdoc />
    public Task SendAccountCreatedEmailAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default) =>
        SendToResolvedUsersAsync(
            ticketId: null,
            ticketNumber: null,
            EmailTypes.AccountCreated,
            newTicketStatus: null,
            [targetUserId],
            BuildExcludedSet(null),
            requireActiveRecipient: true,
            cancellationToken);

    /// <inheritdoc />
    public Task SendUserRolesChangedEmailAsync(
        Guid targetUserId,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default) =>
        SendToResolvedUsersAsync(
            ticketId: null,
            ticketNumber: null,
            EmailTypes.UserRolesChanged,
            newTicketStatus: null,
            [targetUserId],
            BuildExcludedSet(excludedActorUserId),
            requireActiveRecipient: true,
            cancellationToken);

    /// <inheritdoc />
    public Task SendAccountStatusChangedEmailAsync(
        Guid targetUserId,
        bool isActivated,
        Guid? excludedActorUserId,
        CancellationToken cancellationToken = default) =>
        SendToResolvedUsersAsync(
            ticketId: null,
            ticketNumber: null,
            isActivated ? EmailTypes.AccountActivated : EmailTypes.AccountDeactivated,
            newTicketStatus: null,
            [targetUserId],
            BuildExcludedSet(excludedActorUserId),
            requireActiveRecipient: isActivated,
            cancellationToken);

    private async Task SendToResolvedUsersAsync(
        Guid? ticketId,
        string? ticketNumber,
        string emailType,
        TicketStatus? newTicketStatus,
        IReadOnlyCollection<Guid>? recipientUserIds,
        IReadOnlySet<Guid> excludedUserIds,
        bool requireActiveRecipient,
        CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        if (ticketId.HasValue && ticketId.Value == Guid.Empty)
        {
            return;
        }

        if (recipientUserIds is null || recipientUserIds.Count == 0)
        {
            return;
        }

        try
        {
            var recipients = await ResolveUsersAsync(
                recipientUserIds,
                excludedUserIds,
                requireActiveRecipient,
                cancellationToken);

            if (recipients.Count == 0)
            {
                return;
            }

            await DispatchToRecipientsAsync(
                ticketId,
                ticketNumber,
                emailType,
                newTicketStatus,
                recipients,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Unhandled error dispatching {EmailType} email for ticket {TicketId}. Error={SanitizedError}.",
                emailType,
                ticketId,
                SanitizeErrorMessage(ex));
        }
    }

    private async Task<IReadOnlyList<ResolvedRecipient>> ResolveUsersAsync(
        IReadOnlyCollection<Guid> candidateUserIds,
        IReadOnlySet<Guid> excludedUserIds,
        bool requireActive,
        CancellationToken cancellationToken)
    {
        var filteredIds = candidateUserIds
            .Where(id => id != Guid.Empty && !excludedUserIds.Contains(id))
            .Distinct()
            .ToList();

        if (filteredIds.Count == 0)
        {
            return [];
        }

        // Resolve recipients inside an isolated scope using AsNoTracking() and uncancelled DB lookup
        // when needed so post-commit caller cancellation never surfaces as a business failure.
        var queryToken = cancellationToken.IsCancellationRequested ? CancellationToken.None : cancellationToken;
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var query = dbContext.Users
            .AsNoTracking()
            .Where(u => filteredIds.Contains(u.Id));

        if (requireActive)
        {
            query = query.Where(u => u.IsActive);
        }

        var rows = await query
            .Select(u => new { u.Id, u.Email, u.FirstName, u.LastName })
            .ToListAsync(queryToken);

        return DeduplicateAndValidateRecipients(rows.Select(r => (r.Id, (string?)r.Email, r.FirstName, r.LastName)));
    }

    private async Task<IReadOnlyList<ResolvedRecipient>> ResolveActiveAdminsAsync(
        IReadOnlySet<Guid> excludedUserIds,
        CancellationToken cancellationToken)
    {
        var normalizedAdminRole = AppRoles.Admin.ToUpperInvariant();
        var queryToken = cancellationToken.IsCancellationRequested ? CancellationToken.None : cancellationToken;

        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var adminQuery =
            from u in dbContext.Users.AsNoTracking()
            join ur in dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join r in dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where u.IsActive && r.NormalizedName == normalizedAdminRole
            select new { u.Id, u.Email, u.FirstName, u.LastName };

        if (excludedUserIds.Count > 0)
        {
            var excludedList = excludedUserIds.ToList();
            adminQuery = adminQuery.Where(x => !excludedList.Contains(x.Id));
        }

        var rows = await adminQuery
            .Distinct()
            .ToListAsync(queryToken);

        return DeduplicateAndValidateRecipients(rows.Select(r => (r.Id, (string?)r.Email, r.FirstName, r.LastName)));
    }

    private static IReadOnlyList<ResolvedRecipient> DeduplicateAndValidateRecipients(
        IEnumerable<(Guid Id, string? Email, string FirstName, string LastName)> rawRecipients)
    {
        var seenUserIds = new HashSet<Guid>();
        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resolved = new List<ResolvedRecipient>();

        foreach (var row in rawRecipients)
        {
            if (row.Id == Guid.Empty || !seenUserIds.Add(row.Id))
            {
                continue;
            }

            var trimmedEmail = row.Email?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmedEmail) ||
                trimmedEmail.Length > MaxRecipientEmailLength ||
                !MailAddress.TryCreate(trimmedEmail, out _) ||
                !MailboxAddress.TryParse(trimmedEmail, out _))
            {
                continue;
            }

            if (!seenEmails.Add(trimmedEmail))
            {
                continue;
            }

            var displayName = $"{row.FirstName} {row.LastName}".Trim();
            resolved.Add(new ResolvedRecipient(row.Id, trimmedEmail, displayName));
        }

        return resolved;
    }

    private static IReadOnlyList<ResolvedRecipient> MergeUniqueRecipients(
        params IReadOnlyList<ResolvedRecipient>[] groups)
    {
        var seenUserIds = new HashSet<Guid>();
        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<ResolvedRecipient>();

        foreach (var group in groups)
        {
            foreach (var recipient in group)
            {
                if (!seenUserIds.Add(recipient.UserId) || !seenEmails.Add(recipient.Email))
                {
                    continue;
                }

                merged.Add(recipient);
            }
        }

        return merged;
    }

    private async Task DispatchToRecipientsAsync(
        Guid? ticketId,
        string? ticketNumber,
        string emailType,
        TicketStatus? newTicketStatus,
        IReadOnlyList<ResolvedRecipient> recipients,
        CancellationToken cancellationToken)
    {
        if (_outboxSignal is not null)
        {
            await EnqueueOutboxBatchAsync(
                ticketId,
                ticketNumber,
                emailType,
                newTicketStatus,
                recipients);
            return;
        }

        foreach (var recipient in recipients)
        {
            await DeliverSingleRecipientAsync(
                ticketId,
                ticketNumber,
                emailType,
                newTicketStatus,
                recipient,
                cancellationToken);
        }
    }

    private async Task EnqueueOutboxBatchAsync(
        Guid? ticketId,
        string? ticketNumber,
        string emailType,
        TicketStatus? newTicketStatus,
        IReadOnlyList<ResolvedRecipient> recipients)
    {
        if (recipients.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var logsToAdd = new List<EmailLog>(recipients.Count);
        var outboxToAdd = new List<EmailOutboxItem>(recipients.Count);

        foreach (var recipient in recipients)
        {
            try
            {
                var template = EmailTemplateBuilder.Build(
                    emailType,
                    recipient.DisplayName,
                    ticketNumber,
                    newTicketStatus);

                var logId = Guid.NewGuid();
                logsToAdd.Add(new EmailLog
                {
                    Id = logId,
                    TicketId = ticketId,
                    RecipientEmail = recipient.Email,
                    Subject = template.Subject,
                    EmailType = template.EmailType,
                    Status = EmailStatus.Pending,
                    ErrorMessage = null,
                    AttemptCount = 0,
                    CreatedAtUtc = now,
                    LastAttemptAtUtc = null,
                    SentAtUtc = null
                });

                outboxToAdd.Add(new EmailOutboxItem
                {
                    Id = Guid.NewGuid(),
                    EmailLogId = logId,
                    TicketId = ticketId,
                    RecipientEmail = recipient.Email,
                    RecipientDisplayName = recipient.DisplayName,
                    EmailType = template.EmailType,
                    TicketNumber = ticketNumber,
                    NewTicketStatus = newTicketStatus,
                    Status = EmailOutboxStatus.Pending,
                    AttemptCount = 0,
                    NextAttemptAtUtc = now,
                    LockedUntilUtc = null,
                    LockToken = null,
                    CreatedAtUtc = now,
                    ProcessedAtUtc = null,
                    LastError = null
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    "Failed to prepare email outbox item for {EmailType} (TicketId={TicketId}, UserId={UserId}). Error={SanitizedError}.",
                    emailType,
                    ticketId,
                    recipient.UserId,
                    SanitizeErrorMessage(ex));
            }
        }

        if (outboxToAdd.Count == 0)
        {
            return;
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            dbContext.EmailLogs.AddRange(logsToAdd);
            dbContext.EmailOutboxItems.AddRange(outboxToAdd);
            await dbContext.SaveChangesAsync(CancellationToken.None);
            _outboxSignal!.Signal();
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Failed to persist EmailOutbox batch for {EmailType} (TicketId={TicketId}). Error={SanitizedError}.",
                emailType,
                ticketId,
                SanitizeErrorMessage(ex));
        }
    }

    private async Task DeliverSingleRecipientAsync(
        Guid? ticketId,
        string? ticketNumber,
        string emailType,
        TicketStatus? newTicketStatus,
        ResolvedRecipient recipient,
        CancellationToken cancellationToken)
    {
        EmailTemplateBuilder.RenderedEmailTemplate template;
        MimeMessage message;
        try
        {
            template = EmailTemplateBuilder.Build(
                emailType,
                recipient.DisplayName,
                ticketNumber,
                newTicketStatus);

            message = BuildMimeMessage(recipient, template);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Failed to build email template or MIME message for {EmailType} (TicketId={TicketId}, UserId={UserId}). Error={SanitizedError}.",
                emailType,
                ticketId,
                recipient.UserId,
                SanitizeErrorMessage(ex));
            return;
        }

        var emailLog = new EmailLog
        {
            Id = Guid.NewGuid(),
            TicketId = ticketId,
            RecipientEmail = recipient.Email,
            Subject = template.Subject,
            EmailType = template.EmailType,
            Status = EmailStatus.Pending,
            ErrorMessage = null,
            AttemptCount = 0,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            LastAttemptAtUtc = null,
            SentAtUtc = null
        };

        if (!await TryInsertPendingEmailLogAsync(emailLog))
        {
            return;
        }

        var maxRetries = Math.Clamp(_options.MaxRetries, 0, EmailOptions.MaxSupportedRetries);
        var maxAttempts = 1 + maxRetries;
        var attemptTimeoutMs = Math.Clamp(_options.TimeoutMs, 1_000, EmailOptions.MaxSupportedTimeoutMs);
        var retryDelayMs = Math.Clamp(_options.RetryDelayMs, 0, EmailOptions.MaxSupportedRetryDelayMs);

        var attemptsPerformed = 0;
        DateTimeOffset? lastAttemptAtUtc = null;
        string? finalErrorMessage = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                finalErrorMessage = "Delivery cancelled after business transaction commit.";
                break;
            }

            attemptsPerformed = attempt;
            lastAttemptAtUtc = DateTimeOffset.UtcNow;

            try
            {
                using var timeoutCts = new CancellationTokenSource(attemptTimeoutMs);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

                await _smtpSender.SendAsync(message, linkedCts.Token);

                var sentAtUtc = DateTimeOffset.UtcNow;
                await TryUpdateEmailLogOutcomeAsync(
                    emailLog.Id,
                    EmailStatus.Sent,
                    attemptsPerformed,
                    lastAttemptAtUtc.Value,
                    sentAtUtc,
                    errorMessage: null);

                _logger.LogInformation(
                    "Delivered {EmailType} email log {EmailLogId} (TicketId={TicketId}) on attempt {AttemptCount}.",
                    template.EmailType,
                    emailLog.Id,
                    ticketId,
                    attemptsPerformed);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                finalErrorMessage = "Delivery cancelled after business transaction commit.";
                _logger.LogWarning(
                    "Email delivery cancelled by caller for {EmailType} log {EmailLogId} (TicketId={TicketId}) on attempt {AttemptCount}.",
                    template.EmailType,
                    emailLog.Id,
                    ticketId,
                    attemptsPerformed);
                break;
            }
            catch (OperationCanceledException)
            {
                finalErrorMessage = "SMTP delivery attempt timed out.";
                _logger.LogWarning(
                    "SMTP delivery attempt {AttemptCount}/{MaxAttempts} timed out for {EmailType} log {EmailLogId} (TicketId={TicketId}).",
                    attemptsPerformed,
                    maxAttempts,
                    template.EmailType,
                    emailLog.Id,
                    ticketId);
            }
            catch (Exception ex)
            {
                finalErrorMessage = SanitizeErrorMessage(ex);
                _logger.LogWarning(
                    "SMTP delivery attempt {AttemptCount}/{MaxAttempts} failed for {EmailType} log {EmailLogId} (TicketId={TicketId}). Error={SanitizedError}.",
                    attemptsPerformed,
                    maxAttempts,
                    template.EmailType,
                    emailLog.Id,
                    ticketId,
                    finalErrorMessage);
            }

            if (attempt < maxAttempts && retryDelayMs > 0)
            {
                try
                {
                    await Task.Delay(retryDelayMs, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    finalErrorMessage = "Delivery cancelled after business transaction commit.";
                    break;
                }
            }
        }

        await TryUpdateEmailLogOutcomeAsync(
            emailLog.Id,
            EmailStatus.Failed,
            attemptsPerformed,
            lastAttemptAtUtc,
            sentAtUtc: null,
            errorMessage: finalErrorMessage ?? "Email delivery failed.");
    }

    private MimeMessage BuildMimeMessage(
        ResolvedRecipient recipient,
        EmailTemplateBuilder.RenderedEmailTemplate template) =>
        BuildMimeMessage(_options, recipient.Email, recipient.DisplayName, template);

    internal static MimeMessage BuildMimeMessage(
        EmailOptions options,
        string recipientEmail,
        string recipientDisplayName,
        EmailTemplateBuilder.RenderedEmailTemplate template)
    {
        var fromAddress = options.FromAddress.Trim();
        var fromName = options.FromName.Trim();

        var mimeMessage = new MimeMessage();
        mimeMessage.From.Add(new MailboxAddress(fromName, fromAddress));
        mimeMessage.To.Add(new MailboxAddress(recipientDisplayName, recipientEmail));
        mimeMessage.Subject = template.Subject;

        var bodyBuilder = new BodyBuilder
        {
            TextBody = template.TextBody,
            HtmlBody = template.HtmlBody
        };
        mimeMessage.Body = bodyBuilder.ToMessageBody();
        return mimeMessage;
    }

    private async Task<bool> TryInsertPendingEmailLogAsync(EmailLog emailLog)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            dbContext.EmailLogs.Add(emailLog);
            await dbContext.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Failed to persist initial Pending EmailLog {EmailLogId} for {EmailType} (TicketId={TicketId}). Error={SanitizedError}.",
                emailLog.Id,
                emailLog.EmailType,
                emailLog.TicketId,
                SanitizeErrorMessage(ex));
            return false;
        }
    }

    private async Task TryUpdateEmailLogOutcomeAsync(
        Guid emailLogId,
        EmailStatus status,
        int attemptCount,
        DateTimeOffset? lastAttemptAtUtc,
        DateTimeOffset? sentAtUtc,
        string? errorMessage)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

            var log = await dbContext.EmailLogs.FirstOrDefaultAsync(e => e.Id == emailLogId, CancellationToken.None);
            if (log is null)
            {
                return;
            }

            log.Status = status;
            log.AttemptCount = attemptCount;
            log.LastAttemptAtUtc = lastAttemptAtUtc;
            log.SentAtUtc = sentAtUtc;
            log.ErrorMessage = errorMessage;

            await dbContext.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Failed to update EmailLog {EmailLogId} to status {Status} after {AttemptCount} attempt(s). Error={SanitizedError}.",
                emailLogId,
                status,
                attemptCount,
                SanitizeErrorMessage(ex));
        }
    }

    private static IReadOnlySet<Guid> BuildExcludedSet(Guid? excludedActorUserId, Guid? additionalExcludedUserId = null)
    {
        var set = new HashSet<Guid>();
        if (excludedActorUserId.HasValue && excludedActorUserId.Value != Guid.Empty)
        {
            set.Add(excludedActorUserId.Value);
        }

        if (additionalExcludedUserId.HasValue && additionalExcludedUserId.Value != Guid.Empty)
        {
            set.Add(additionalExcludedUserId.Value);
        }

        return set;
    }

    private string SanitizeErrorMessage(Exception ex) =>
        SanitizeErrorMessage(_options, ex);

    internal static string SanitizeErrorMessage(EmailOptions options, Exception ex)
    {
        var raw = ex.Message;
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = ex.GetType().Name;
        }
        else
        {
            raw = $"{ex.GetType().Name}: {raw}";
        }

        if (!string.IsNullOrEmpty(options.Password))
        {
            raw = raw.Replace(options.Password, "[REDACTED]", StringComparison.Ordinal);
        }

        if (!string.IsNullOrEmpty(options.Username))
        {
            raw = raw.Replace(options.Username, "[REDACTED]", StringComparison.Ordinal);
        }

        raw = System.Text.RegularExpressions.Regex.Replace(
            raw,
            @"://[^/\s:@]+:[^/\s@]+@",
            "://[REDACTED]:[REDACTED]@");

        var normalized = raw
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();

        return normalized.Length <= MaxSanitizedErrorLength
            ? normalized
            : normalized[..MaxSanitizedErrorLength];
    }
}
