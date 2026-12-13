using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using Moq;

namespace HelpDesk.Tests;

public sealed class TicketCommentPostCommitEmailTests
{
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        private readonly Action<LogLevel, string>? _onLog;

        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public RecordingLogger(Action<LogLevel, string>? onLog = null)
        {
            _onLog = onLog;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            Entries.Add((logLevel, message));
            _onLog?.Invoke(logLevel, message);
        }
    }

    [Fact]
    public async Task CreateCommentAsync_RequestCancelledAfterCommit_StillDispatchesEmailWithNonCancelledToken()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-postcancel@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee-postcancel@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
        ticket.AssignedToId = assignee.Id;
        await db.SaveChangesAsync();

        using var requestCts = new CancellationTokenSource();
        CancellationToken? capturedEmailToken = null;
        var emailInvoked = false;

        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendPublicCommentAddedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                requester.Id,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, IReadOnlyCollection<Guid>, Guid?, CancellationToken>((_, _, _, _, ct) =>
            {
                emailInvoked = true;
                capturedEmailToken = ct;
                ct.ThrowIfCancellationRequested();
            })
            .Returns(Task.CompletedTask);

        // Cancel the request token immediately after transaction commit (when LogInformation fires).
        var logger = new RecordingLogger<TicketCommentService>((level, message) =>
        {
            if (level == LogLevel.Information && message.Contains("Created comment", StringComparison.Ordinal))
            {
                requestCts.Cancel();
            }
        });

        var notificationService = new NotificationService(db, NullLogger<NotificationService>.Instance);
        var commentService = new TicketCommentService(db, notificationService, emailMock.Object, logger);

        var result = await commentService.CreateCommentAsync(
            ticket.Id,
            requester.Id,
            "Public follow-up after commit",
            isInternal: false,
            requestCts.Token);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Data);
        Assert.True(requestCts.IsCancellationRequested);
        Assert.True(emailInvoked);
        Assert.NotNull(capturedEmailToken);
        Assert.False(capturedEmailToken!.Value.IsCancellationRequested);
        Assert.Equal(CancellationToken.None, capturedEmailToken.Value);

        var persistedComments = await db.TicketComments.AsNoTracking().Where(c => c.TicketId == ticket.Id).ToListAsync();
        Assert.Single(persistedComments);

        var persistedNotifications = await db.Notifications.AsNoTracking().Where(n => n.TicketId == ticket.Id).ToListAsync();
        Assert.Single(persistedNotifications);
        Assert.Equal(assignee.Id, persistedNotifications[0].UserId);
        Assert.Equal(NotificationTypes.CommentAdded, persistedNotifications[0].NotificationType);
    }

    [Fact]
    public async Task CreateCommentAsync_RequestCancelledBeforeCommit_ThrowsWithoutPersistingOrSendingEmail()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-precancel@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee-precancel@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
        ticket.AssignedToId = assignee.Id;
        await db.SaveChangesAsync();

        using var requestCts = new CancellationTokenSource();

        var notificationMock = new Mock<INotificationService>();
        notificationMock
            .Setup(n => n.StageTicketNotificationsAsync(
                It.IsAny<Guid>(),
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<bool>(),
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => requestCts.Cancel())
            .ReturnsAsync(Array.Empty<Notification>());

        var emailMock = new Mock<IEmailService>(MockBehavior.Strict);
        var commentService = new TicketCommentService(
            db,
            notificationMock.Object,
            emailMock.Object,
            NullLogger<TicketCommentService>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            commentService.CreateCommentAsync(
                ticket.Id,
                requester.Id,
                "Should cancel before commit",
                isInternal: false,
                requestCts.Token));

        Assert.Empty(await db.TicketComments.AsNoTracking().Where(c => c.TicketId == ticket.Id).ToListAsync());
        emailMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateCommentAsync_EmailServiceThrowsAfterCommit_PreservesCommentAndLogsSanitizedWarning()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-emailfail@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee-emailfail@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
        ticket.AssignedToId = assignee.Id;
        await db.SaveChangesAsync();

        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendPublicCommentAddedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                requester.Id,
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated SMTP dispatch failure secret-token-xyz"));

        var logger = new RecordingLogger<TicketCommentService>();
        var notificationService = new NotificationService(db, NullLogger<NotificationService>.Instance);
        var commentService = new TicketCommentService(db, notificationService, emailMock.Object, logger);

        var result = await commentService.CreateCommentAsync(
            ticket.Id,
            requester.Id,
            "Comment when email fails",
            isInternal: false);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Data);
        Assert.Single(await db.TicketComments.AsNoTracking().Where(c => c.TicketId == ticket.Id).ToListAsync());

        var warning = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains(EmailTypes.PublicCommentAdded, warning.Message);
        Assert.Contains("InvalidOperationException", warning.Message);
        Assert.DoesNotContain("secret-token-xyz", warning.Message);
    }

    [Fact]
    public async Task SendPublicCommentAddedEmailAsync_PerRecipientFailure_DoesNotPreventOtherRecipients()
    {
        var dbName = $"HelpDeskCommentEmailIsolation_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options =>
            options.UseInMemoryDatabase(dbName)
                   .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        await using var sp = services.BuildServiceProvider();

        Guid ticketId;
        string ticketNumber;
        Guid requesterId;
        Guid assigneeId;
        Guid adminActorId;

        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-iso@example.com", AppRoles.Requester);
            var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee-iso@example.com", AppRoles.Assignee);
            var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-iso@example.com", AppRoles.Admin);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
            ticketId = ticket.Id;
            ticketNumber = ticket.TicketNumber;
            requesterId = requester.Id;
            assigneeId = assignee.Id;
            adminActorId = admin.Id;
        }

        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) =>
            {
                if (msg.To.Mailboxes.Any(m => m.Address == "req-iso@example.com"))
                {
                    throw new InvalidOperationException("Simulated per-recipient SMTP failure");
                }
            })
            .Returns(Task.CompletedTask);

        var emailService = new EmailService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            smtpMock.Object,
            Options.Create(new EmailOptions
            {
                Enabled = true,
                Host = "smtp.example.com",
                Port = 587,
                FromAddress = "noreply@helpdesk.local",
                FromName = "HelpDesk",
                MaxRetries = 0
            }),
            NullLogger<EmailService>.Instance);

        await emailService.SendPublicCommentAddedEmailAsync(
            ticketId,
            ticketNumber,
            [requesterId, assigneeId, requesterId],
            adminActorId,
            CancellationToken.None);

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var logs = await verifyDb.EmailLogs.AsNoTracking().ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.Contains(logs, l => l.RecipientEmail == "req-iso@example.com" && l.EmailType == EmailTypes.PublicCommentAdded && l.Status == EmailStatus.Failed);
        Assert.Contains(logs, l => l.RecipientEmail == "assignee-iso@example.com" && l.EmailType == EmailTypes.PublicCommentAdded && l.Status == EmailStatus.Sent);
    }

    [Fact]
    public async Task CreateCommentAsync_InternalComment_DoesNotSendPublicEmail_AndPreservesVisibilityRules()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-int@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee-int@example.com", AppRoles.Assignee);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-int@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
        ticket.AssignedToId = assignee.Id;
        await db.SaveChangesAsync();

        var emailMock = new Mock<IEmailService>(MockBehavior.Strict);
        var notificationService = new NotificationService(db, NullLogger<NotificationService>.Instance);
        var commentService = new TicketCommentService(db, notificationService, emailMock.Object, NullLogger<TicketCommentService>.Instance);

        var forbiddenResult = await commentService.CreateCommentAsync(
            ticket.Id,
            requester.Id,
            "Requester cannot post internal",
            isInternal: true);
        Assert.False(forbiddenResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, forbiddenResult.ErrorKind);

        var internalResult = await commentService.CreateCommentAsync(
            ticket.Id,
            assignee.Id,
            "Internal triage note",
            isInternal: true);
        Assert.True(internalResult.Succeeded);

        var notifications = await db.Notifications.AsNoTracking().Where(n => n.TicketId == ticket.Id).ToListAsync();
        var adminNotification = Assert.Single(notifications);
        Assert.Equal(admin.Id, adminNotification.UserId);
        Assert.Equal(NotificationTypes.InternalCommentAdded, adminNotification.NotificationType);

        emailMock.VerifyNoOtherCalls();
    }
}
