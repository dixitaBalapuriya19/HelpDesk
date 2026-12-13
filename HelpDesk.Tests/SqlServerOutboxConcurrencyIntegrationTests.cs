using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Background;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using Moq;

namespace HelpDesk.Tests;

/// <summary>
/// Live SQL Server integration tests verifying durable AI work items, EmailOutbox concurrency,
/// sp_getapplock serialization, lease expiry recovery, retries, shutdown release, and crash-window semantics.
/// Each test run uses an isolated temporary database and deletes it on completion.
/// </summary>
public sealed class SqlServerOutboxConcurrencyIntegrationTests : IAsyncLifetime
{
    private readonly string _connectionString =
        $"Server=localhost;Database=HelpDesk_IntTest_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True;";

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<HelpDeskDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        await using var db = new HelpDeskDbContext(options);
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        var options = new DbContextOptionsBuilder<HelpDeskDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        await using var db = new HelpDeskDbContext(options);
        await db.Database.EnsureDeletedAsync();
    }

    private ServiceProvider BuildSqlServiceProvider(
        IAiProvider? aiProvider = null,
        ISmtpEmailSender? smtpSender = null,
        AiOptions? aiOptions = null,
        EmailOptions? emailOptions = null)
    {
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options => options.UseSqlServer(_connectionString));
        services.AddLogging();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddSingleton(aiProvider ?? new Mock<IAiProvider>().Object);
        services.AddSingleton(smtpSender ?? new Mock<ISmtpEmailSender>().Object);
        services.AddSingleton(Options.Create(aiOptions ?? new AiOptions
        {
            Enabled = true,
            Provider = "Gemini",
            BaseUrl = "https://api.example.com/v1/chat/completions",
            Model = "gemini-test",
            ApiKey = "test-secret",
            MaxRetries = 1,
            RetryBaseDelayMs = 1,
            RetryMaxDelayMs = 10
        }));
        services.AddSingleton(Options.Create(emailOptions ?? new EmailOptions
        {
            Enabled = true,
            Host = "smtp.example.com",
            Port = 587,
            Username = "user-secret",
            Password = "pass-secret",
            FromAddress = "noreply@helpdesk.local",
            FromName = "HelpDesk",
            MaxRetries = 1,
            RetryDelayMs = 1,
            TimeoutMs = 5_000
        }));
        services.AddScoped<IAiTicketService, AiTicketService>();
        services.AddScoped<AiPriorityWorkProcessor>();
        services.AddScoped<EmailOutboxProcessor>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task SqlServer_AiDurableWork_SurvivesRestart_PreventsDuplicateClaims_AndRecoversExpiredLease()
    {
        var aiCalls = 0;
        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                Interlocked.Increment(ref aiCalls);
                await Task.Delay(50);
                return new AiPriorityRecommendationOutput(TicketPriority.High, "Payroll delay priority.", "gemini-test");
            });

        await using var sp1 = BuildSqlServiceProvider(aiProvider: providerMock.Object);
        await using var sp2 = BuildSqlServiceProvider(aiProvider: providerMock.Object);

        Guid ticketId;
        await using (var seedScope = sp1.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, $"req-sqlai-{Guid.NewGuid():N}@example.com", AppRoles.Requester);
            var (_, sub) = await TestDbContextFactory.SeedCategoryAsync(db, $"Cat-{Guid.NewGuid():N}", $"Sub-{Guid.NewGuid():N}", TicketPriority.Medium);

            var queue = new AiPriorityRecommendationQueue();
            var ticketService = new TicketService(
                db,
                new NotificationService(db, NullLogger<NotificationService>.Instance),
                NullLogger<TicketService>.Instance,
                aiPriorityQueue: queue);

            var created = await ticketService.CreateTicketAsync(new CreateTicketRequestDto
            {
                Title = "SQL Server Durable AI",
                Description = "Verify atomic ticket + AI work item persistence",
                SubCategoryId = sub.Id
            }, requester.Id);
            Assert.True(created.Succeeded);
            ticketId = created.Data!.Id;
        }

        // Verify unique TicketId constraint prevents duplicate AiPriorityWorkItem rows
        await using (var dupScope = sp1.CreateAsyncScope())
        {
            var db = dupScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            db.AiPriorityWorkItems.Add(new AiPriorityWorkItem
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                Status = AiPriorityWorkStatus.Pending,
                AttemptCount = 0,
                NextAttemptAtUtc = DateTimeOffset.UtcNow,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // Two independent processors race to claim the same Pending item (simulates multi-instance + restart recovery)
        var proc1 = sp1.CreateAsyncScope().ServiceProvider.GetRequiredService<AiPriorityWorkProcessor>();
        var proc2 = sp2.CreateAsyncScope().ServiceProvider.GetRequiredService<AiPriorityWorkProcessor>();
        var counts = await Task.WhenAll(proc1.ProcessDueBatchAsync(), proc2.ProcessDueBatchAsync());

        Assert.Equal(1, counts.Sum());
        Assert.Equal(1, aiCalls);

        // Completed work is not processed again
        Assert.Equal(0, await proc1.ProcessDueBatchAsync());

        // Verify expired lease recovery
        await using (var expireScope = sp1.CreateAsyncScope())
        {
            var db = expireScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var item = await db.AiPriorityWorkItems.FirstAsync(w => w.TicketId == ticketId);
            item.Status = AiPriorityWorkStatus.Processing;
            item.LockToken = Guid.NewGuid();
            item.LockedUntilUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }

        var recoveredCount = await proc2.ProcessDueBatchAsync();
        Assert.Equal(1, recoveredCount);
        // Recommendation already existed, so no duplicate AI call was made
        Assert.Equal(1, aiCalls);

        await using (var verifyScope = sp1.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var item = await db.AiPriorityWorkItems.AsNoTracking().FirstAsync(w => w.TicketId == ticketId);
            Assert.Equal(AiPriorityWorkStatus.Completed, item.Status);
            var rec = Assert.Single(await db.AIPriorityRecommendations.AsNoTracking().Where(r => r.TicketId == ticketId).ToListAsync());
            Assert.Equal(TicketPriority.High, rec.RecommendedPriority);
            var ticket = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticketId);
            Assert.Equal(TicketPriority.Medium, ticket.Priority);
        }
    }

    [Fact]
    public async Task SqlServer_AiDurableWork_RetriesAndMarksFailedAfterMaxRetries()
    {
        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Simulated Gemini outage"));

        await using var sp = BuildSqlServiceProvider(aiProvider: providerMock.Object);

        Guid ticketId;
        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, $"req-aifail-{Guid.NewGuid():N}@example.com", AppRoles.Requester);
            var (_, sub) = await TestDbContextFactory.SeedCategoryAsync(db, $"CatF-{Guid.NewGuid():N}", $"SubF-{Guid.NewGuid():N}", TicketPriority.Low);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, sub.Id);
            ticketId = ticket.Id;

            var now = DateTimeOffset.UtcNow;
            db.AiPriorityWorkItems.Add(new AiPriorityWorkItem
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                Status = AiPriorityWorkStatus.Pending,
                AttemptCount = 0,
                NextAttemptAtUtc = now,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
            await db.SaveChangesAsync();
        }

        using var scope = sp.CreateAsyncScope();
        var proc = scope.ServiceProvider.GetRequiredService<AiPriorityWorkProcessor>();

        // Attempt 1 fails -> rescheduled as Pending with AttemptCount = 1
        Assert.Equal(1, await proc.ProcessDueBatchAsync());
        await using (var midScope = sp.CreateAsyncScope())
        {
            var db = midScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var item = await db.AiPriorityWorkItems.AsNoTracking().FirstAsync(w => w.TicketId == ticketId);
            Assert.Equal(AiPriorityWorkStatus.Pending, item.Status);
            Assert.Equal(1, item.AttemptCount);
        }

        await Task.Delay(25);

        // Attempt 2 fails (MaxRetries = 1 -> maxAttempts = 2) -> marked Failed
        Assert.Equal(1, await proc.ProcessDueBatchAsync());
        await using (var endScope = sp.CreateAsyncScope())
        {
            var db = endScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var item = await db.AiPriorityWorkItems.AsNoTracking().FirstAsync(w => w.TicketId == ticketId);
            Assert.Equal(AiPriorityWorkStatus.Failed, item.Status);
            Assert.Equal(2, item.AttemptCount);
        }

        // Failed item is not reclaimed automatically
        Assert.Equal(0, await proc.ProcessDueBatchAsync());
    }

    [Fact]
    public async Task SqlServer_EmailOutbox_ConcurrentWorkers_BoundedConcurrency_AndCrashWindowAtLeastOnce()
    {
        var activeSends = 0;
        var maxObservedConcurrency = 0;
        var totalSmtpAccepts = 0;
        var concurrencyLock = new object();

        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                var current = Interlocked.Increment(ref activeSends);
                lock (concurrencyLock)
                {
                    if (current > maxObservedConcurrency)
                    {
                        maxObservedConcurrency = current;
                    }
                }
                await Task.Delay(60);
                Interlocked.Increment(ref totalSmtpAccepts);
                Interlocked.Decrement(ref activeSends);
            });

        await using var sp1 = BuildSqlServiceProvider(smtpSender: smtpMock.Object);
        await using var sp2 = BuildSqlServiceProvider(smtpSender: smtpMock.Object);

        // Seed 6 due outbox items + EmailLogs
        var now = DateTimeOffset.UtcNow;
        var logIds = new List<Guid>();
        await using (var seedScope = sp1.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            for (var i = 0; i < 6; i++)
            {
                var logId = Guid.NewGuid();
                logIds.Add(logId);
                db.EmailLogs.Add(new EmailLog
                {
                    Id = logId,
                    RecipientEmail = $"user{i}@example.com",
                    Subject = $"HelpDesk Subject {i}",
                    EmailType = EmailTypes.TicketCreated,
                    Status = EmailStatus.Pending,
                    AttemptCount = 0,
                    CreatedAtUtc = now
                });
                db.EmailOutboxItems.Add(new EmailOutboxItem
                {
                    Id = Guid.NewGuid(),
                    EmailLogId = logId,
                    RecipientEmail = $"user{i}@example.com",
                    RecipientDisplayName = $"User {i}",
                    EmailType = EmailTypes.TicketCreated,
                    TicketNumber = $"HD-SQL-{i:D2}",
                    Status = EmailOutboxStatus.Pending,
                    AttemptCount = 0,
                    NextAttemptAtUtc = now,
                    CreatedAtUtc = now
                });
            }
            await db.SaveChangesAsync();
        }

        // Two independent workers race to claim and deliver the 6 items
        var proc1 = sp1.CreateAsyncScope().ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
        var proc2 = sp2.CreateAsyncScope().ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
        var claimedCounts = await Task.WhenAll(proc1.ProcessDueBatchAsync(), proc2.ProcessDueBatchAsync());

        Assert.Equal(6, claimedCounts.Sum());
        Assert.Equal(6, totalSmtpAccepts);
        Assert.InRange(maxObservedConcurrency, 1, EmailOutboxProcessor.DefaultMaxConcurrency);

        // Sent records are not reclaimed
        Assert.Equal(0, await proc1.ProcessDueBatchAsync());

        // Crash-window simulation: SMTP accepted message (already counted above), but simulate process crash
        // before MarkSentAsync committed (EmailOutboxItem stuck Processing with expired lease, EmailLog still Pending).
        await using (var crashScope = sp1.CreateAsyncScope())
        {
            var db = crashScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var firstLogId = logIds[0];
            var outbox = await db.EmailOutboxItems.FirstAsync(o => o.EmailLogId == firstLogId);
            var log = await db.EmailLogs.FirstAsync(l => l.Id == firstLogId);
            outbox.Status = EmailOutboxStatus.Processing;
            outbox.AttemptCount = 0;
            outbox.LockToken = Guid.NewGuid();
            outbox.LockedUntilUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
            outbox.ProcessedAtUtc = null;
            log.Status = EmailStatus.Pending;
            log.SentAtUtc = null;
            await db.SaveChangesAsync();
        }

        // Recovery worker reclaims expired lease and delivers (at-least-once -> totalSmtpAccepts becomes 7)
        var recovered = await proc2.ProcessDueBatchAsync();
        Assert.Equal(1, recovered);
        Assert.Equal(7, totalSmtpAccepts);

        await using (var verifyScope = sp1.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var logs = await db.EmailLogs.AsNoTracking().ToListAsync();
            var outbox = await db.EmailOutboxItems.AsNoTracking().ToListAsync();
            Assert.All(logs, l => Assert.Equal(EmailStatus.Sent, l.Status));
            Assert.All(outbox, o => Assert.Equal(EmailOutboxStatus.Sent, o.Status));
        }
    }

    [Fact]
    public async Task SqlServer_EmailOutbox_ShutdownCancellationReleasesClaimedItem_ForRestartRecovery()
    {
        var sendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var smtpMock = new Mock<ISmtpEmailSender>();
        using var shutdownCts = new CancellationTokenSource();

        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Returns(async (MimeMessage _, CancellationToken ct) =>
            {
                sendStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            });

        await using var sp = BuildSqlServiceProvider(smtpSender: smtpMock.Object);
        var logId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            db.EmailLogs.Add(new EmailLog
            {
                Id = logId,
                RecipientEmail = "shutdown@example.com",
                Subject = "Shutdown Test",
                EmailType = EmailTypes.TicketCreated,
                Status = EmailStatus.Pending,
                AttemptCount = 0,
                CreatedAtUtc = now
            });
            db.EmailOutboxItems.Add(new EmailOutboxItem
            {
                Id = Guid.NewGuid(),
                EmailLogId = logId,
                RecipientEmail = "shutdown@example.com",
                RecipientDisplayName = "Shutdown User",
                EmailType = EmailTypes.TicketCreated,
                TicketNumber = "HD-SD-01",
                Status = EmailOutboxStatus.Pending,
                AttemptCount = 0,
                NextAttemptAtUtc = now,
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync();
        }

        using var scope = sp.CreateAsyncScope();
        var proc = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
        var runTask = proc.ProcessDueBatchAsync(shutdownCts.Token);

        await sendStarted.Task;
        shutdownCts.Cancel();
        await runTask;

        await using (var verifyScope = sp.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var item = await db.EmailOutboxItems.AsNoTracking().FirstAsync(o => o.EmailLogId == logId);
            Assert.Equal(EmailOutboxStatus.Pending, item.Status);
            Assert.Null(item.LockToken);
            Assert.Null(item.LockedUntilUtc);
        }
    }
}
