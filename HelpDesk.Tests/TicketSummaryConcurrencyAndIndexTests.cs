using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Migrations;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace HelpDesk.Tests;

public sealed class TicketSummaryConcurrencyAndIndexTests
{
    private static AiOptions CreateAiOptions() => new()
    {
        Enabled = true,
        Provider = "Gemini",
        BaseUrl = "https://api.example.com/v1/chat/completions",
        Model = "gemini-test",
        ApiKey = "test-secret-key"
    };

    private static HelpDeskDbContext CreateSharedInMemoryContext(string dbName) =>
        new(new DbContextOptionsBuilder<HelpDeskDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    [Fact]
    public async Task GenerateOrRefreshSummaryAsync_CreatesThenUpdatesSingleCanonicalRow_WithoutDuplicates()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-sum-cur@example.com", AppRoles.Requester);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-sum-cur@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);

        var callNumber = 0;
        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                callNumber++;
                return new AiTicketSummaryOutput($"Summary v{callNumber}", "gemini-test");
            });

        var service = new AiTicketService(
            db,
            providerMock.Object,
            new Mock<INotificationService>().Object,
            Options.Create(CreateAiOptions()),
            NullLogger<AiTicketService>.Instance);

        var created = await service.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: false, admin.Id);
        Assert.True(created.Succeeded);
        Assert.Equal("Summary v1", created.Data!.SummaryText);
        Assert.Single(await db.TicketSummaries.AsNoTracking().Where(s => s.TicketId == ticket.Id).ToListAsync());

        // Refresh updates the same canonical row rather than inserting a duplicate.
        var refreshed = await service.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: true, admin.Id);
        Assert.True(refreshed.Succeeded);
        Assert.Equal("Summary v2", refreshed.Data!.SummaryText);
        Assert.Equal(created.Data.Id, refreshed.Data.Id);
        Assert.Single(await db.TicketSummaries.AsNoTracking().Where(s => s.TicketId == ticket.Id).ToListAsync());

        // Non-refresh when existing summary is current preserves existing summary without calling AI.
        var cached = await service.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: false, admin.Id);
        Assert.True(cached.Succeeded);
        Assert.Equal("Summary v2", cached.Data!.SummaryText);
        Assert.Equal(2, callNumber);
    }

    [Fact]
    public async Task GenerateOrRefreshSummaryAsync_ConcurrentRequests_DoNotCreateDuplicates_AndDiscardStaleOverwrite()
    {
        var dbName = $"HelpDeskSummaryRace_{Guid.NewGuid():N}";
        Guid ticketId;
        Guid adminId;

        await using (var seedDb = CreateSharedInMemoryContext(dbName))
        {
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(seedDb, "req-race@example.com", AppRoles.Requester);
            var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(seedDb, "admin-race@example.com", AppRoles.Admin);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(seedDb);
            var ticket = await TestDbContextFactory.SeedTicketAsync(seedDb, requester.Id, subCategory.Id);
            ticketId = ticket.Id;
            adminId = admin.Id;
        }

        var slowAiStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSlowAiToFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var slowProvider = new Mock<IAiProvider>();
        slowProvider
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                slowAiStarted.SetResult();
                await allowSlowAiToFinish.Task;
                return new AiTicketSummaryOutput("Stale older summary", "gemini-test");
            });

        var fastProvider = new Mock<IAiProvider>();
        fastProvider
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiTicketSummaryOutput("Fresh newer summary", "gemini-test"));

        await using var dbSlow = CreateSharedInMemoryContext(dbName);
        await using var dbFast = CreateSharedInMemoryContext(dbName);

        var slowService = new AiTicketService(
            dbSlow,
            slowProvider.Object,
            new Mock<INotificationService>().Object,
            Options.Create(CreateAiOptions()),
            NullLogger<AiTicketService>.Instance);

        var fastService = new AiTicketService(
            dbFast,
            fastProvider.Object,
            new Mock<INotificationService>().Object,
            Options.Create(CreateAiOptions()),
            NullLogger<AiTicketService>.Instance);

        // Start slower request A before ticket is updated.
        var slowTask = slowService.GenerateOrRefreshSummaryAsync(ticketId, refresh: true, adminId);
        await slowAiStarted.Task;

        // Ticket is updated while request A is in-flight at AI provider.
        await using (var updateDb = CreateSharedInMemoryContext(dbName))
        {
            var ticket = await updateDb.Tickets.FirstAsync(t => t.Id == ticketId);
            ticket.UpdatedAtUtc = DateTimeOffset.UtcNow.AddSeconds(5);
            await updateDb.SaveChangesAsync();
        }

        // Faster request B runs after the ticket update and commits the newer summary.
        var fastResult = await fastService.GenerateOrRefreshSummaryAsync(ticketId, refresh: true, adminId);
        Assert.True(fastResult.Succeeded);
        Assert.Equal("Fresh newer summary", fastResult.Data!.SummaryText);

        // Allow slower request A to finish; it must discard its stale summary and preserve B's newer summary.
        allowSlowAiToFinish.SetResult();
        var slowResult = await slowTask;
        Assert.True(slowResult.Succeeded);
        Assert.Equal("Fresh newer summary", slowResult.Data!.SummaryText);

        await using var verifyDb = CreateSharedInMemoryContext(dbName);
        var summaries = await verifyDb.TicketSummaries.AsNoTracking().Where(s => s.TicketId == ticketId).ToListAsync();
        var canonical = Assert.Single(summaries);
        Assert.Equal("Fresh newer summary", canonical.SummaryText);
    }

    [Fact]
    public async Task GenerateOrRefreshSummaryAsync_TicketUpdatedDuringGeneration_WithNoPriorSummary_ReturnsConflictAndDiscards()
    {
        var dbName = $"HelpDeskSummaryStaleNew_{Guid.NewGuid():N}";
        Guid ticketId;
        Guid adminId;

        await using (var seedDb = CreateSharedInMemoryContext(dbName))
        {
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(seedDb, "req-stalenew@example.com", AppRoles.Requester);
            var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(seedDb, "admin-stalenew@example.com", AppRoles.Admin);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(seedDb);
            var ticket = await TestDbContextFactory.SeedTicketAsync(seedDb, requester.Id, subCategory.Id);
            ticketId = ticket.Id;
            adminId = admin.Id;
        }

        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await using var updateDb = CreateSharedInMemoryContext(dbName);
                var ticket = await updateDb.Tickets.FirstAsync(t => t.Id == ticketId);
                ticket.UpdatedAtUtc = DateTimeOffset.UtcNow.AddSeconds(10);
                await updateDb.SaveChangesAsync();

                return new AiTicketSummaryOutput("Stale first summary", "gemini-test");
            });

        await using var db = CreateSharedInMemoryContext(dbName);
        var service = new AiTicketService(
            db,
            providerMock.Object,
            new Mock<INotificationService>().Object,
            Options.Create(CreateAiOptions()),
            NullLogger<AiTicketService>.Instance);

        var result = await service.GenerateOrRefreshSummaryAsync(ticketId, refresh: true, adminId);
        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Conflict, result.ErrorKind);
        Assert.Empty(await db.TicketSummaries.AsNoTracking().Where(s => s.TicketId == ticketId).ToListAsync());
    }

    [Fact]
    public async Task GenerateOrRefreshSummaryAsync_ProviderFailure_PreservesExistingSummary()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-pres@example.com", AppRoles.Requester);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-pres@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);

        var shouldFail = false;
        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                if (shouldFail)
                {
                    throw new HttpRequestException("Simulated provider outage");
                }

                return new AiTicketSummaryOutput("Existing valid summary", "gemini-test");
            });

        var service = new AiTicketService(
            db,
            providerMock.Object,
            new Mock<INotificationService>().Object,
            Options.Create(CreateAiOptions()),
            NullLogger<AiTicketService>.Instance);

        var initial = await service.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: false, admin.Id);
        Assert.True(initial.Succeeded);

        shouldFail = true;
        var failedRefresh = await service.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: true, admin.Id);
        Assert.False(failedRefresh.Succeeded);
        Assert.Equal(TicketOperationErrorKind.UnexpectedFailure, failedRefresh.ErrorKind);

        var stored = await service.GetTicketSummaryAsync(ticket.Id, admin.Id);
        Assert.True(stored.Succeeded);
        Assert.Equal("Existing valid summary", stored.Data!.SummaryText);
    }

    [Fact]
    public void DbContextModel_ContainsExpectedUniqueAndCompositeIndexes_AndPreservesExistingConstraints()
    {
        var options = new DbContextOptionsBuilder<HelpDeskDbContext>()
            .UseSqlServer("Server=localhost;Database=HelpDeskDb;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;

        using var db = new HelpDeskDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        // TicketSummaries unique TicketId
        var summaryEntity = model.FindEntityType(typeof(TicketSummary))!;
        var summaryTicketIdx = Assert.Single(summaryEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["TicketId"]));
        Assert.True(summaryTicketIdx.IsUnique);

        // Tickets indexes (unique TicketNumber preserved + new composite & filtered indexes)
        var ticketEntity = model.FindEntityType(typeof(Ticket))!;
        Assert.Contains(ticketEntity.GetIndexes(), i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(["TicketNumber"]));
        Assert.Contains(ticketEntity.GetIndexes(), i => i.Properties.Select(p => p.Name).SequenceEqual(["AssignedToId", "Status"]));
        Assert.Contains(ticketEntity.GetIndexes(), i => i.Properties.Select(p => p.Name).SequenceEqual(["RequesterId", "CreatedAtUtc", "Id"]));
        Assert.Contains(ticketEntity.GetIndexes(), i => i.Properties.Select(p => p.Name).SequenceEqual(["CreatedAtUtc", "Id"]));

        var resolvedIdx = Assert.Single(ticketEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["ResolvedAtUtc"]));
        Assert.Equal("[Status] = 'Resolved' AND [ResolvedAtUtc] IS NOT NULL", resolvedIdx.GetFilter());
        Assert.Equal(["CreatedAtUtc"], resolvedIdx.GetIncludeProperties());

        // Approvals: unique filtered IX_Approvals_TicketId preserved + composite indexes
        var approvalEntity = model.FindEntityType(typeof(Approval))!;
        var pendingUniqueIdx = Assert.Single(approvalEntity.GetIndexes(), i =>
            i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(["TicketId"]));
        Assert.Equal("[ApprovalStatus] = 'Pending'", pendingUniqueIdx.GetFilter());

        var approvalTicketIdx = Assert.Single(approvalEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["TicketId", "RequestedAtUtc", "Id"]));
        Assert.Equal(["ApprovalStatus", "DecidedAtUtc"], approvalTicketIdx.GetIncludeProperties());

        Assert.Contains(approvalEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["ApprovalStatus", "RequestedAtUtc", "Id"]));

        // Notifications & child tables
        var notificationEntity = model.FindEntityType(typeof(Notification))!;
        Assert.Contains(notificationEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["UserId", "IsRead", "CreatedAtUtc", "Id"]));

        var commentEntity = model.FindEntityType(typeof(TicketComment))!;
        Assert.Contains(commentEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["TicketId", "IsInternal", "CreatedAtUtc", "Id"]));

        var statusHistoryEntity = model.FindEntityType(typeof(TicketStatusHistory))!;
        Assert.Contains(statusHistoryEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["TicketId", "ChangedAtUtc", "Id"]));

        var assignmentHistoryEntity = model.FindEntityType(typeof(TicketAssignmentHistory))!;
        Assert.Contains(assignmentHistoryEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["TicketId", "AssignedAtUtc", "Id"]));

        var aiPrioEntity = model.FindEntityType(typeof(AIPriorityRecommendation))!;
        Assert.Contains(aiPrioEntity.GetIndexes(), i =>
            i.Properties.Select(p => p.Name).SequenceEqual(["TicketId", "CreatedAtUtc", "Id"]));
    }

    [Fact]
    public void Migration_OptimizeIndexesAndUniqueTicketSummary_UpAndDownAreSymmetric()
    {
        var migration = new OptimizeIndexesAndUniqueTicketSummary();

        var upCreates = migration.UpOperations.OfType<CreateIndexOperation>().Select(o => (o.Table ?? string.Empty, o.Name)).ToHashSet();
        var upDrops = migration.UpOperations.OfType<DropIndexOperation>().Select(o => (o.Table ?? string.Empty, o.Name)).ToHashSet();

        var downDrops = migration.DownOperations.OfType<DropIndexOperation>().Select(o => (o.Table ?? string.Empty, o.Name)).ToHashSet();
        var downCreates = migration.DownOperations.OfType<CreateIndexOperation>().Select(o => (o.Table ?? string.Empty, o.Name)).ToHashSet();

        Assert.Equal(upCreates, downDrops);
        Assert.Equal(upDrops, downCreates);
        Assert.Equal(12, upCreates.Count);
        Assert.Equal(8, upDrops.Count);
    }
}
