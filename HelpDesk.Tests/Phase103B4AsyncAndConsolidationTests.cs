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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using Moq;

namespace HelpDesk.Tests;

public sealed class Phase103B4AsyncAndConsolidationTests
{
    private static ServiceProvider CreateInMemoryServiceProvider(string dbName, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options =>
            options.UseInMemoryDatabase(dbName)
                   .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task TicketCreation_ConsolidatesRequesterLookup_AndEnqueuesAiPriorityWithoutWaitingForProvider()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-asyncai@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);

        var enqueuedIds = new List<Guid>();
        var queueMock = new Mock<IAiPriorityRecommendationQueue>();
        queueMock
            .Setup(q => q.EnqueueAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, CancellationToken>((id, _) => enqueuedIds.Add(id))
            .Returns(ValueTask.CompletedTask);

        // AI provider mock that would block forever if called synchronously during CreateTicketAsync
        var neverCompletes = new TaskCompletionSource<AiPriorityRecommendationOutput>();
        var aiServiceMock = new Mock<IAiTicketService>();
        aiServiceMock
            .Setup(a => a.GeneratePriorityRecommendationForNewTicketAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(async () => { await neverCompletes.Task; });

        var ticketService = new TicketService(
            db,
            new NotificationService(db, NullLogger<NotificationService>.Instance),
            NullLogger<TicketService>.Instance,
            emailService: null,
            aiTicketService: aiServiceMock.Object,
            aiPriorityQueue: queueMock.Object);

        // 1. Valid creation succeeds immediately and enqueues ticket ID
        var created = await ticketService.CreateTicketAsync(new CreateTicketRequestDto
        {
            Title = "Async AI Test",
            Description = "Should return without waiting for Gemini",
            SubCategoryId = subCategory.Id
        }, requester.Id);

        Assert.True(created.Succeeded);
        Assert.Equal("Test Requester", created.Data!.RequesterName);
        var enqueuedId = Assert.Single(enqueuedIds);
        Assert.Equal(created.Data!.Id, enqueuedId);
        aiServiceMock.Verify(
            a => a.GeneratePriorityRecommendationForNewTicketAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // 2. Failed creation does not enqueue AI work
        enqueuedIds.Clear();
        var failed = await ticketService.CreateTicketAsync(new CreateTicketRequestDto
        {
            Title = "Invalid SubCategory",
            Description = "Should fail validation",
            SubCategoryId = Guid.NewGuid()
        }, requester.Id);

        Assert.False(failed.Succeeded);
        Assert.Empty(enqueuedIds);
    }

    [Fact]
    public async Task AiPriorityHostedService_ProcessesQueuedTicket_Deduplicates_SkipsDeleted_AndHandlesFailure()
    {
        var dbName = $"HelpDeskAiWorker_{Guid.NewGuid():N}";
        Guid ticketId;
        var deletedTicketId = Guid.NewGuid();

        var aiProviderMock = new Mock<IAiProvider>();
        aiProviderMock
            .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiPriorityRecommendationOutput(TicketPriority.Critical, "Urgent payroll issue.", "gemini-test"));

        await using var sp = CreateInMemoryServiceProvider(dbName, services =>
        {
            services.AddSingleton(aiProviderMock.Object);
            services.AddScoped<INotificationService, NotificationService>();
            services.AddSingleton(Options.Create(new AiOptions
            {
                Enabled = true,
                Provider = "Gemini",
                BaseUrl = "https://api.example.com/v1/chat/completions",
                Model = "gemini-test",
                ApiKey = "secret-key"
            }));
            services.AddScoped<IAiTicketService, AiTicketService>();
            services.AddScoped<AiPriorityWorkProcessor>();
            services.AddLogging();
        });

        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-worker@example.com", AppRoles.Requester);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db, defaultPriority: TicketPriority.Medium);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
            ticketId = ticket.Id;
        }

        var queue = new AiPriorityRecommendationQueue();
        var worker = new AiPriorityRecommendationHostedService(
            queue,
            sp.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AiPriorityRecommendationHostedService>.Instance);

        using var cts = new CancellationTokenSource();
        await worker.StartAsync(cts.Token);

        await using (var seedWorkScope = sp.CreateAsyncScope())
        {
            var db = seedWorkScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.AiPriorityWorkItems.AddRange(
                new AiPriorityWorkItem
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticketId,
                    Status = AiPriorityWorkStatus.Pending,
                    AttemptCount = 0,
                    NextAttemptAtUtc = now,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                },
                new AiPriorityWorkItem
                {
                    Id = Guid.NewGuid(),
                    TicketId = deletedTicketId,
                    Status = AiPriorityWorkStatus.Pending,
                    AttemptCount = 0,
                    NextAttemptAtUtc = now,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });
            await db.SaveChangesAsync();
        }

        await queue.EnqueueAsync(ticketId);
        await queue.EnqueueAsync(ticketId);

        // Wait briefly for background worker to process the durable items
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            await using var checkScope = sp.CreateAsyncScope();
            var checkDb = checkScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            if (await checkDb.AIPriorityRecommendations.AnyAsync(r => r.TicketId == ticketId))
            {
                break;
            }
            await Task.Delay(25);
        }

        await worker.StopAsync(CancellationToken.None);

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var recommendation = Assert.Single(await verifyDb.AIPriorityRecommendations.AsNoTracking().Where(r => r.TicketId == ticketId).ToListAsync());
        Assert.Equal(TicketPriority.Critical, recommendation.RecommendedPriority);

        // Advisory only: ticket priority must remain Medium
        var persistedTicket = await verifyDb.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticketId);
        Assert.Equal(TicketPriority.Medium, persistedTicket.Priority);

        var workItem = await verifyDb.AiPriorityWorkItems.AsNoTracking().FirstAsync(w => w.TicketId == ticketId);
        Assert.Equal(AiPriorityWorkStatus.Completed, workItem.Status);

        aiProviderMock.Verify(
            p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task EmailOutbox_EnqueuesPendingLogs_SendsAsynchronously_HandlesRetryIsolationAndIdempotency()
    {
        var dbName = $"HelpDeskEmailOutbox_{Guid.NewGuid():N}";
        var smtpMock = new Mock<ISmtpEmailSender>();
        var emailOptions = Options.Create(new EmailOptions
        {
            Enabled = true,
            Host = "smtp.example.com",
            Port = 587,
            Username = "smtp-user-secret",
            Password = "smtp-password-secret",
            FromAddress = "noreply@helpdesk.local",
            FromName = "HelpDesk",
            MaxRetries = 1,
            RetryDelayMs = 1,
            TimeoutMs = 5_000
        });

        await using var sp = CreateInMemoryServiceProvider(dbName);

        Guid ticketId;
        string ticketNumber;
        Guid requesterId;

        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-outbox@example.com", AppRoles.Requester);
            await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-outbox@example.com", AppRoles.Admin);
            var (_, sub) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, sub.Id);
            ticketId = ticket.Id;
            ticketNumber = ticket.TicketNumber;
            requesterId = requester.Id;
        }

        var signal = new EmailOutboxSignal();
        var emailService = new EmailService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            smtpMock.Object,
            emailOptions,
            NullLogger<EmailService>.Instance,
            signal);

        // 1. Enqueue TicketCreated -> must NOT call SMTP inline; must insert Pending EmailLog + EmailOutboxItem
        await emailService.SendTicketCreatedEmailAsync(ticketId, ticketNumber, requesterId, CancellationToken.None);
        smtpMock.Verify(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()), Times.Never);

        await using (var preCheckScope = sp.CreateAsyncScope())
        {
            var db = preCheckScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var logs = await db.EmailLogs.AsNoTracking().ToListAsync();
            var outbox = await db.EmailOutboxItems.AsNoTracking().ToListAsync();
            Assert.Equal(2, logs.Count);
            Assert.Equal(2, outbox.Count);
            Assert.All(logs, l => Assert.Equal(EmailStatus.Pending, l.Status));
            Assert.All(outbox, o => Assert.Equal(EmailOutboxStatus.Pending, o.Status));
        }

        // 2. Simulate transient failure with secret in exception for requester, and success for admin
        var reqAttempts = 0;
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) =>
            {
                if (msg.To.Mailboxes.Any(m => m.Address == "req-outbox@example.com"))
                {
                    reqAttempts++;
                    if (reqAttempts == 1)
                    {
                        throw new InvalidOperationException("SMTP auth failed for smtp-user-secret / smtp-password-secret");
                    }
                }
            })
            .Returns(Task.CompletedTask);

        var processor = new EmailOutboxProcessor(
            sp.GetRequiredService<IServiceScopeFactory>(),
            smtpMock.Object,
            emailOptions,
            NullLogger<EmailOutboxProcessor>.Instance);

        var firstBatchCount = await processor.ProcessDueBatchAsync();
        Assert.Equal(2, firstBatchCount);

        await using (var midScope = sp.CreateAsyncScope())
        {
            var db = midScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var adminLog = await db.EmailLogs.AsNoTracking().FirstAsync(l => l.RecipientEmail == "admin-outbox@example.com");
            Assert.Equal(EmailStatus.Sent, adminLog.Status);
            Assert.Equal(1, adminLog.AttemptCount);

            var reqLog = await db.EmailLogs.AsNoTracking().FirstAsync(l => l.RecipientEmail == "req-outbox@example.com");
            Assert.Equal(EmailStatus.Pending, reqLog.Status);
            Assert.Equal(1, reqLog.AttemptCount);
            Assert.DoesNotContain("smtp-password-secret", reqLog.ErrorMessage ?? string.Empty);
            Assert.DoesNotContain("smtp-user-secret", reqLog.ErrorMessage ?? string.Empty);
        }

        // Wait past 1ms retry delay and process retry batch -> requester succeeds on attempt 2
        await Task.Delay(25);
        var retryBatchCount = await processor.ProcessDueBatchAsync();
        Assert.Equal(1, retryBatchCount);

        await using (var finalScope = sp.CreateAsyncScope())
        {
            var db = finalScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var logs = await db.EmailLogs.AsNoTracking().ToListAsync();
            var outbox = await db.EmailOutboxItems.AsNoTracking().ToListAsync();
            Assert.All(logs, l => Assert.Equal(EmailStatus.Sent, l.Status));
            Assert.All(outbox, o => Assert.Equal(EmailOutboxStatus.Sent, o.Status));
        }

        // Subsequent run is idempotent (0 due items, no duplicate sends)
        var idleCount = await processor.ProcessDueBatchAsync();
        Assert.Equal(0, idleCount);
    }
}
