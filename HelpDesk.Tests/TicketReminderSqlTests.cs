using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Background;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace HelpDesk.Tests;

/// <summary>
/// Live SQL Server tests for inactivity reminders. Reminder de-duplication relies on a conditional
/// UPDATE and transactions, which the EF Core in-memory provider cannot model, so these run against a
/// temporary database that is deleted afterwards.
/// </summary>
public sealed class TicketReminderSqlTests : IAsyncLifetime
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly string _connectionString =
        SqlTestConnection.Create($"HelpDesk_Reminders_{Guid.NewGuid():N}");

    public async Task InitializeAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.EnsureDeletedAsync();
    }

    private HelpDeskDbContext CreateDbContext() => new(
        new DbContextOptionsBuilder<HelpDeskDbContext>().UseSqlServer(_connectionString).Options);

    private sealed record Seed(Guid Requester, Guid Assignee, Guid Admin, Guid SubCategoryId);

    private static TicketReminderOptions Options(bool enabled = true, int assigneeHours = 24, int approvalHours = 24) =>
        new()
        {
            Enabled = enabled,
            AssigneeInactivityHours = assigneeHours,
            ApprovalPendingHours = approvalHours,
            BatchSize = 100
        };

    private static TicketReminderProcessor CreateProcessor(
        IServiceProvider sp,
        TicketReminderOptions options,
        INotificationService? notifications = null)
    {
        var db = sp.GetRequiredService<HelpDeskDbContext>();
        return new TicketReminderProcessor(
            db,
            notifications ?? new NotificationService(db, NullLogger<NotificationService>.Instance),
            Microsoft.Extensions.Options.Options.Create(options),
            NullLogger<TicketReminderProcessor>.Instance);
    }

    private async Task<(ServiceProvider Services, Seed Seed)> SeedAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddHttpContextAccessor();
        services.AddDbContext<HelpDeskDbContext>(o => o.UseSqlServer(_connectionString));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<HelpDeskDbContext>()
            .AddDefaultTokenProviders();
        var sp = services.BuildServiceProvider();

        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        await roleManager.CreateAsync(new IdentityRole<Guid>(AppRoles.Admin));
        var requester = await CreateUserAsync(userManager, "requester@example.com");
        var assignee = await CreateUserAsync(userManager, "assignee@example.com");
        var admin = await CreateUserAsync(userManager, "admin@example.com");
        await userManager.AddToRoleAsync(admin, AppRoles.Admin);

        var category = new Category { Id = Guid.NewGuid(), Name = "General", CreatedAtUtc = BaseTime, IsActive = true };
        var subCategory = new SubCategory
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Name = "Other",
            DefaultPriority = TicketPriority.Medium,
            CreatedAtUtc = BaseTime,
            IsActive = true
        };
        db.Categories.Add(category);
        db.SubCategories.Add(subCategory);
        await db.SaveChangesAsync();

        return (sp, new Seed(requester.Id, assignee.Id, admin.Id, subCategory.Id));
    }

    private static async Task<ApplicationUser> CreateUserAsync(UserManager<ApplicationUser> userManager, string email)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FirstName = "Test",
            LastName = "User",
            IsActive = true
        };
        var result = await userManager.CreateAsync(user);
        Assert.True(result.Succeeded);
        return user;
    }

    private static Guid AddTicket(
        HelpDeskDbContext db,
        Seed seed,
        string ticketNumber,
        TicketStatus status,
        Guid? assigneeId,
        DateTimeOffset lastUpdatedUtc,
        Guid? id = null)
    {
        var ticket = new Ticket
        {
            Id = id ?? Guid.NewGuid(),
            TicketNumber = ticketNumber,
            Title = $"Ticket {ticketNumber}",
            Description = "Reminder test",
            RequesterId = seed.Requester,
            SubCategoryId = seed.SubCategoryId,
            Priority = TicketPriority.Medium,
            Status = status,
            AssignedToId = assigneeId,
            CreatedAtUtc = lastUpdatedUtc,
            UpdatedAtUtc = lastUpdatedUtc
        };
        db.Tickets.Add(ticket);
        return ticket.Id;
    }

    private async Task<int> CountNotificationsAsync(Guid userId, string type)
    {
        await using var db = CreateDbContext();
        return await db.Notifications.CountAsync(n => n.UserId == userId && n.NotificationType == type);
    }

    [Fact]
    public async Task StaleAssignedTicket_IsRemindedOnce_AndNotRepeatedWithinTheWindow()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        Guid ticketId;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            ticketId = AddTicket(db, seed, "HD-REM-001", TicketStatus.InProgress, seed.Assignee, BaseTime.AddHours(-30));
            await db.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var result = await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime);
            Assert.Equal(1, result.AssigneeReminders);
        }

        using (var scope = sp.CreateScope())
        {
            var result = await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime.AddMinutes(15));
            Assert.Equal(0, result.AssigneeReminders);
        }

        Assert.Equal(1, await CountNotificationsAsync(seed.Assignee, NotificationTypes.TicketAttentionReminder));

        await using var verify = CreateDbContext();
        var ticket = await verify.Tickets.AsNoTracking().SingleAsync(t => t.Id == ticketId);
        Assert.Equal(BaseTime, ticket.LastAssigneeReminderAtUtc);
    }

    [Fact]
    public async Task StaleTicket_IsRemindedAgain_OnlyAfterAFullInactivityWindow()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            AddTicket(db, seed, "HD-REM-002", TicketStatus.New, seed.Assignee, BaseTime.AddHours(-200));
            await db.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            Assert.Equal(1, (await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime)).AssigneeReminders);
        }

        using (var scope = sp.CreateScope())
        {
            Assert.Equal(0, (await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime.AddHours(23))).AssigneeReminders);
        }

        using (var scope = sp.CreateScope())
        {
            Assert.Equal(1, (await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime.AddHours(24))).AssigneeReminders);
        }

        Assert.Equal(2, await CountNotificationsAsync(seed.Assignee, NotificationTypes.TicketAttentionReminder));
    }

    [Fact]
    public async Task RecentlyUpdatedResolvedAndUnassignedTickets_AreNotReminded()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            AddTicket(db, seed, "HD-FRESH", TicketStatus.InProgress, seed.Assignee, BaseTime.AddHours(-2));
            AddTicket(db, seed, "HD-RESOLVED", TicketStatus.Resolved, seed.Assignee, BaseTime.AddHours(-500));
            AddTicket(db, seed, "HD-UNASSIGNED", TicketStatus.New, null, BaseTime.AddHours(-500));
            await db.SaveChangesAsync();
        }

        using var scope2 = sp.CreateScope();
        var result = await CreateProcessor(scope2.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime);

        Assert.Equal(0, result.AssigneeReminders);
        Assert.Equal(0, await CountNotificationsAsync(seed.Assignee, NotificationTypes.TicketAttentionReminder));
    }

    [Fact]
    public async Task ConcurrentPasses_SendExactlyOneApprovalReminder()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var ticketId = AddTicket(db, seed, "HD-APR-RACE-001", TicketStatus.WaitingForApproval, seed.Assignee, BaseTime);
            db.Approvals.Add(new Approval
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                RequestedByUserId = seed.Assignee,
                ApprovalStatus = ApprovalStatus.Pending,
                RequestedAtUtc = BaseTime.AddHours(-30)
            });
            await db.SaveChangesAsync();
        }

        // Each pass has its own scope and SQL connection, so the claims race at the database.
        async Task<TicketReminderRunResult> RunPassAsync()
        {
            using var scope = sp.CreateScope();
            return await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RunPassAsync()));

        Assert.Equal(1, results.Sum(r => r.ApprovalReminders));
        Assert.Equal(1, await CountNotificationsAsync(seed.Admin, NotificationTypes.ApprovalReminder));
    }

    [Fact]
    public async Task PendingApproval_OlderThanThreshold_NotifiesAdminsOnce()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var ticketId = AddTicket(db, seed, "HD-APR-001", TicketStatus.WaitingForApproval, seed.Assignee, BaseTime);
            db.Approvals.Add(new Approval
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                RequestedByUserId = seed.Assignee,
                ApprovalStatus = ApprovalStatus.Pending,
                RequestedAtUtc = BaseTime.AddHours(-30)
            });
            await db.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var result = await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime);
            Assert.Equal(1, result.ApprovalReminders);
        }

        using (var scope = sp.CreateScope())
        {
            var result = await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime.AddMinutes(15));
            Assert.Equal(0, result.ApprovalReminders);
        }

        Assert.Equal(1, await CountNotificationsAsync(seed.Admin, NotificationTypes.ApprovalReminder));
    }

    [Fact]
    public async Task DecidedApproval_IsNotReminded()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var ticketId = AddTicket(db, seed, "HD-APR-002", TicketStatus.InProgress, seed.Assignee, BaseTime);
            db.Approvals.Add(new Approval
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                RequestedByUserId = seed.Assignee,
                DecidedByUserId = seed.Admin,
                ApprovalStatus = ApprovalStatus.Approved,
                RequestedAtUtc = BaseTime.AddDays(-5),
                DecidedAtUtc = BaseTime.AddDays(-4)
            });
            await db.SaveChangesAsync();
        }

        using var scope2 = sp.CreateScope();
        var result = await CreateProcessor(scope2.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime);

        Assert.Equal(0, result.ApprovalReminders);
        Assert.Equal(0, await CountNotificationsAsync(seed.Admin, NotificationTypes.ApprovalReminder));
    }

    [Fact]
    public async Task DisabledOption_SendsNothing()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            AddTicket(db, seed, "HD-OFF-001", TicketStatus.InProgress, seed.Assignee, BaseTime.AddDays(-10));
            await db.SaveChangesAsync();
        }

        using var scope2 = sp.CreateScope();
        var result = await CreateProcessor(scope2.ServiceProvider, Options(enabled: false)).ProcessDueRemindersAsync(BaseTime);

        Assert.Equal(0, result.AssigneeReminders);
        Assert.Equal(0, result.ApprovalReminders);
    }

    [Fact]
    public async Task ConcurrentPasses_SendExactlyOneReminderPerTicket()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            AddTicket(db, seed, "HD-RACE-001", TicketStatus.InProgress, seed.Assignee, BaseTime.AddDays(-10));
            await db.SaveChangesAsync();
        }

        async Task<TicketReminderRunResult> RunPassAsync()
        {
            using var scope = sp.CreateScope();
            return await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RunPassAsync()));

        Assert.Equal(1, results.Sum(r => r.AssigneeReminders));
        Assert.Equal(1, await CountNotificationsAsync(seed.Assignee, NotificationTypes.TicketAttentionReminder));
    }

    [Fact]
    public async Task PermanentlyFailingCandidate_DoesNotBlockOtherCandidatesInTheBatch()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;

        // SQL Server orders uniqueidentifier values by bytes, so the lower GUID is processed first in the batch.
        var poisonId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var healthyId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            AddTicket(db, seed, "HD-POISON-001", TicketStatus.InProgress, seed.Assignee, BaseTime.AddDays(-10), poisonId);
            AddTicket(db, seed, "HD-HEALTHY-001", TicketStatus.InProgress, seed.Assignee, BaseTime.AddDays(-10), healthyId);
            await db.SaveChangesAsync();
        }

        var notifications = new Mock<INotificationService>();
        notifications
            .Setup(n => n.StageUserNotificationAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(),
                It.Is<string>(m => m.Contains("HD-POISON-001")),
                It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated permanent failure"));

        using (var scope = sp.CreateScope())
        {
            var result = await CreateProcessor(scope.ServiceProvider, Options(), notifications.Object)
                .ProcessDueRemindersAsync(BaseTime);

            Assert.Equal(1, result.AssigneeReminders);
        }

        await using var check = CreateDbContext();
        var poison = await check.Tickets.AsNoTracking().SingleAsync(t => t.Id == poisonId);
        var healthy = await check.Tickets.AsNoTracking().SingleAsync(t => t.Id == healthyId);
        Assert.Null(poison.LastAssigneeReminderAtUtc);
        Assert.NotNull(healthy.LastAssigneeReminderAtUtc);
    }

    [Fact]
    public async Task NotificationFailure_RollsBackTheClaim_SoTheReminderIsRetried()
    {
        var (sp, seed) = await SeedAsync();
        using var provider = sp;
        Guid ticketId;
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            ticketId = AddTicket(db, seed, "HD-ROLL-001", TicketStatus.InProgress, seed.Assignee, BaseTime.AddDays(-10));
            await db.SaveChangesAsync();
        }

        var failingNotifications = new Mock<INotificationService>();
        failingNotifications
            .Setup(n => n.StageUserNotificationAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated notification failure"));

        using (var scope = sp.CreateScope())
        {
            // The failure is isolated to its candidate: the pass completes, reporting no reminder sent.
            var failedPass = await CreateProcessor(scope.ServiceProvider, Options(), failingNotifications.Object)
                .ProcessDueRemindersAsync(BaseTime);
            Assert.Equal(0, failedPass.AssigneeReminders);
        }

        await using (var check = CreateDbContext())
        {
            var ticket = await check.Tickets.AsNoTracking().SingleAsync(t => t.Id == ticketId);
            Assert.Null(ticket.LastAssigneeReminderAtUtc);
        }

        using (var scope = sp.CreateScope())
        {
            var result = await CreateProcessor(scope.ServiceProvider, Options()).ProcessDueRemindersAsync(BaseTime);
            Assert.Equal(1, result.AssigneeReminders);
        }

        Assert.Equal(1, await CountNotificationsAsync(seed.Assignee, NotificationTypes.TicketAttentionReminder));
    }
}
