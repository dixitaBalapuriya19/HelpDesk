using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Approvals;
using HelpDesk.API.DTOs.Reimbursements;
using HelpDesk.API.DTOs.Reports;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace HelpDesk.Tests;

/// <summary>
/// Live SQL Server tests for the Admin approval and reimbursement filters and the analytics aggregates.
/// These queries rely on SQL-only translations (date-part grouping, correlated "latest approval" subqueries),
/// which the EF Core in-memory provider cannot validate, so they run against a temporary database that is
/// deleted afterwards.
/// </summary>
public sealed class AdminFiltersAndAnalyticsSqlTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Day0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day1 = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day2 = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private readonly string _connectionString =
        SqlTestConnection.Create($"HelpDesk_AdminFilters_{Guid.NewGuid():N}");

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

    private sealed record Fixture(Guid Admin, Guid Requester, Guid Assignee, Guid GeneralSubCategoryId);

    private static async Task<Guid> EnsureRoleAsync(HelpDeskDbContext db, string name)
    {
        var normalized = name.ToUpperInvariant();
        var role = await db.Roles.FirstOrDefaultAsync(r => r.NormalizedName == normalized);
        if (role is not null)
        {
            return role.Id;
        }

        role = new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = name, NormalizedName = normalized };
        db.Roles.Add(role);
        await db.SaveChangesAsync();
        return role.Id;
    }

    private static async Task<Guid> CreateUserAsync(HelpDeskDbContext db, string email, string roleName)
    {
        var roleId = await EnsureRoleAsync(db, roleName);
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            FirstName = roleName,
            LastName = "Tester",
            IsActive = true,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        db.Users.Add(user);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = roleId });
        await db.SaveChangesAsync();
        return user.Id;
    }

    /// <summary>
    /// Seeds five tickets whose created dates, statuses and approval histories are known exactly:
    /// T-001 reimbursement, no approval (NotRequested), requested 100, created Day0.
    /// T-002 reimbursement, rejected then re-requested and still pending (Pending), requested 500, created Day1.
    /// T-003 reimbursement, approved for 300 of 400, resolved Day2, created Day2 (Approved).
    /// T-004 reimbursement, rejected outright (Rejected), requested 250, created Day0, assigned to the assignee.
    /// T-005 general ticket escalated Day2 and still pending, created Day2.
    /// </summary>
    private async Task<Fixture> SeedAsync()
    {
        await using var db = CreateDbContext();

        var admin = await CreateUserAsync(db, "admin@example.com", AppRoles.Admin);
        var requester = await CreateUserAsync(db, "requester@example.com", AppRoles.Requester);
        var assignee = await CreateUserAsync(db, "assignee@example.com", AppRoles.Assignee);

        var category = new Category { Id = Guid.NewGuid(), Name = "Finance & Payroll", CreatedAtUtc = Day0, IsActive = true };
        var reimbursementSub = new SubCategory
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Name = "Expense Reimbursement",
            DefaultPriority = TicketPriority.High,
            CreatedAtUtc = Day0,
            IsActive = true
        };
        var generalSub = new SubCategory
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Name = "General Finance",
            DefaultPriority = TicketPriority.Medium,
            CreatedAtUtc = Day0,
            IsActive = true
        };
        db.Categories.Add(category);
        db.SubCategories.AddRange(reimbursementSub, generalSub);
        await db.SaveChangesAsync();

        var t1 = AddTicket(db, requester, reimbursementSub.Id, "T-001", TicketStatus.InProgress, Day0, null);
        AddReimbursement(db, t1, 100m, null, Day0);

        var t2 = AddTicket(db, requester, reimbursementSub.Id, "T-002", TicketStatus.WaitingForApproval, Day1, assignee);
        AddReimbursement(db, t2, 500m, null, Day1);
        AddApproval(db, t2, requester, ApprovalStatus.Rejected, Day0, Day0.AddHours(1));
        AddApproval(db, t2, requester, ApprovalStatus.Pending, Day1, null);

        var t3 = AddTicket(db, requester, reimbursementSub.Id, "T-003", TicketStatus.Resolved, Day2, assignee, Day2.AddHours(6));
        AddReimbursement(db, t3, 400m, 300m, Day2);
        AddApproval(db, t3, requester, ApprovalStatus.Approved, Day1, Day2);

        var t4 = AddTicket(db, requester, reimbursementSub.Id, "T-004", TicketStatus.InProgress, Day0, assignee);
        AddReimbursement(db, t4, 250m, null, Day0);
        AddApproval(db, t4, requester, ApprovalStatus.Rejected, Day1, Day1.AddHours(2));

        var t5 = AddTicket(db, requester, generalSub.Id, "T-005", TicketStatus.WaitingForApproval, Day2, null);
        AddApproval(db, t5, requester, ApprovalStatus.Pending, Day2, null);

        await db.SaveChangesAsync();

        return new Fixture(admin, requester, assignee, generalSub.Id);
    }

    private static Guid AddTicket(
        HelpDeskDbContext db,
        Guid requesterId,
        Guid subCategoryId,
        string ticketNumber,
        TicketStatus status,
        DateTimeOffset createdAtUtc,
        Guid? assigneeId,
        DateTimeOffset? resolvedAtUtc = null)
    {
        var id = Guid.NewGuid();
        db.Tickets.Add(new Ticket
        {
            Id = id,
            TicketNumber = ticketNumber,
            Title = $"Ticket {ticketNumber}",
            Description = "Admin filter test",
            RequesterId = requesterId,
            SubCategoryId = subCategoryId,
            Priority = TicketPriority.Medium,
            Status = status,
            AssignedToId = assigneeId,
            CreatedAtUtc = createdAtUtc,
            UpdatedAtUtc = resolvedAtUtc ?? createdAtUtc,
            ResolvedAtUtc = resolvedAtUtc
        });
        return id;
    }

    private static void AddReimbursement(
        HelpDeskDbContext db,
        Guid ticketId,
        decimal requested,
        decimal? approved,
        DateTimeOffset createdAtUtc)
    {
        db.ReimbursementDetails.Add(new ReimbursementDetail
        {
            Id = Guid.NewGuid(),
            TicketId = ticketId,
            RequestedAmount = requested,
            ApprovedAmount = approved,
            ExpenseDescription = "Travel",
            ExpenseDate = createdAtUtc.AddDays(-2),
            CreatedAtUtc = createdAtUtc
        });
    }

    private static void AddApproval(
        HelpDeskDbContext db,
        Guid ticketId,
        Guid requestedBy,
        ApprovalStatus status,
        DateTimeOffset requestedAtUtc,
        DateTimeOffset? decidedAtUtc)
    {
        db.Approvals.Add(new Approval
        {
            Id = Guid.NewGuid(),
            TicketId = ticketId,
            RequestedByUserId = requestedBy,
            ApprovalStatus = status,
            RequestedAtUtc = requestedAtUtc,
            DecidedAtUtc = decidedAtUtc,
            DecidedByUserId = decidedAtUtc.HasValue ? requestedBy : null
        });
    }

    private static ReimbursementService CreateReimbursementService(HelpDeskDbContext db) =>
        new(db, new NotificationService(db, NullLogger<NotificationService>.Instance),
            NullLogger<ReimbursementService>.Instance, new NoOpAuditService());

    private static ApprovalService CreateApprovalService(HelpDeskDbContext db) =>
        new(db, new NotificationService(db, NullLogger<NotificationService>.Instance),
            new Mock<IEmailService>().Object, NullLogger<ApprovalService>.Instance, new NoOpAuditService());

    private static DateTimeOffset StartOfUtcDay(DateTimeOffset value) =>
        new(value.UtcDateTime.Date, TimeSpan.Zero);

    private static DateTimeOffset EndOfUtcDay(DateTimeOffset value) =>
        StartOfUtcDay(value).AddDays(1).AddTicks(-1);

    private static void AssertBucket(
        ReimbursementSummaryReportDto summary,
        ReimbursementRequestStatus status,
        int count,
        decimal requested,
        decimal approved)
    {
        var bucket = summary.ByStatus.Single(b => b.Status == status);
        Assert.Equal(count, bucket.Count);
        Assert.Equal(requested, bucket.RequestedAmount);
        Assert.Equal(approved, bucket.ApprovedAmount);
    }

    // ---------- Approvals ----------

    [Fact]
    public async Task GetApprovalsAsync_Admin_FiltersByStatus()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = CreateApprovalService(db);

        var pending = await service.GetApprovalsAsync(
            new ApprovalListQueryParametersDto { Status = ApprovalStatus.Pending, PageSize = 50 },
            seed.Admin);

        Assert.True(pending.Succeeded);
        Assert.Equal(2, pending.Data!.TotalCount);
        Assert.All(pending.Data.Items, i => Assert.Equal(ApprovalStatus.Pending, i.ApprovalStatus));

        var rejected = await service.GetApprovalsAsync(
            new ApprovalListQueryParametersDto { Status = ApprovalStatus.Rejected, PageSize = 50 },
            seed.Admin);

        Assert.Equal(2, rejected.Data!.TotalCount);
    }

    [Fact]
    public async Task GetApprovalsAsync_Admin_FiltersByRequestedAndDecidedDates()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = CreateApprovalService(db);

        // Only T-005's escalation was requested on Day2.
        var requestedOnDay2 = await service.GetApprovalsAsync(
            new ApprovalListQueryParametersDto
            {
                RequestedFromUtc = StartOfUtcDay(Day2),
                RequestedToUtc = EndOfUtcDay(Day2)
            },
            seed.Admin);
        Assert.Equal(1, requestedOnDay2.Data!.TotalCount);

        // Only T-003's approval was decided on Day2.
        var decidedOnDay2 = await service.GetApprovalsAsync(
            new ApprovalListQueryParametersDto
            {
                DecidedFromUtc = StartOfUtcDay(Day2),
                DecidedToUtc = EndOfUtcDay(Day2)
            },
            seed.Admin);
        Assert.Equal(1, decidedOnDay2.Data!.TotalCount);
        Assert.Equal(ApprovalStatus.Approved, decidedOnDay2.Data.Items[0].ApprovalStatus);
    }

    [Fact]
    public async Task GetApprovalsAsync_NonAdmin_IsForbidden()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = CreateApprovalService(db);

        var result = await service.GetApprovalsAsync(new ApprovalListQueryParametersDto(), seed.Requester);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
    }

    // ---------- Reimbursements ----------

    [Theory]
    [InlineData(ReimbursementRequestStatus.NotRequested, "T-001")]
    [InlineData(ReimbursementRequestStatus.Pending, "T-002")]
    [InlineData(ReimbursementRequestStatus.Approved, "T-003")]
    [InlineData(ReimbursementRequestStatus.Rejected, "T-004")]
    public async Task GetAdminReimbursementsAsync_FiltersByLatestApprovalStatus(
        ReimbursementRequestStatus status,
        string expectedTicketNumber)
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = CreateReimbursementService(db);

        var result = await service.GetAdminReimbursementsAsync(
            new ReimbursementListQueryParametersDto { Status = status },
            seed.Admin);

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Data!.TotalCount);
        Assert.Equal(expectedTicketNumber, result.Data.Items[0].TicketNumber);
        Assert.Equal(status, result.Data.Items[0].RequestStatus);
    }

    [Fact]
    public async Task GetAdminReimbursementsAsync_PagesWithServerSideTotals()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = CreateReimbursementService(db);

        var page1 = await service.GetAdminReimbursementsAsync(
            new ReimbursementListQueryParametersDto { Page = 1, PageSize = 3 }, seed.Admin);
        var page2 = await service.GetAdminReimbursementsAsync(
            new ReimbursementListQueryParametersDto { Page = 2, PageSize = 3 }, seed.Admin);

        Assert.Equal(4, page1.Data!.TotalCount);
        Assert.Equal(2, page1.Data.TotalPages);
        Assert.Equal(3, page1.Data.Items.Count);
        Assert.Single(page2.Data!.Items);
        Assert.DoesNotContain(page2.Data.Items[0].Id, page1.Data.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAdminReimbursementsAsync_NonAdmin_IsForbidden()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = CreateReimbursementService(db);

        var result = await service.GetAdminReimbursementsAsync(
            new ReimbursementListQueryParametersDto(),
            seed.Assignee);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
    }

    // ---------- Analytics ----------

    [Fact]
    public async Task GetReimbursementSummaryAsync_ReturnsTotalsAndStatusDistribution()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = new AdminReportService(db);

        var result = await service.GetReimbursementSummaryAsync(new ReportDateRangeQueryDto(), seed.Admin);

        Assert.True(result.Succeeded);
        var summary = result.Data!;
        Assert.Equal(4, summary.TotalCount);
        Assert.Equal(1250m, summary.TotalRequestedAmount);
        Assert.Equal(300m, summary.TotalApprovedAmount);

        AssertBucket(summary, ReimbursementRequestStatus.NotRequested, 1, 100m, 0m);
        AssertBucket(summary, ReimbursementRequestStatus.Pending, 1, 500m, 0m);
        AssertBucket(summary, ReimbursementRequestStatus.Approved, 1, 400m, 300m);
        AssertBucket(summary, ReimbursementRequestStatus.Rejected, 1, 250m, 0m);
    }

    [Fact]
    public async Task GetReimbursementSummaryAsync_RespectsCreatedDateRange()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = new AdminReportService(db);

        // T-002 (Day1) is the only reimbursement created on or after Day1; T-001 and T-004 are Day0 and T-003 is Day2.
        var result = await service.GetReimbursementSummaryAsync(
            new ReportDateRangeQueryDto { FromUtc = StartOfUtcDay(Day1), ToUtc = EndOfUtcDay(Day1) },
            seed.Admin);

        Assert.Equal(1, result.Data!.TotalCount);
        Assert.Equal(500m, result.Data.TotalRequestedAmount);
    }

    [Fact]
    public async Task GetTicketTrendsAsync_CountsPerDayAndZeroFillsEmptyDays()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = new AdminReportService(db);

        // Range runs to Day2 + 2 days, so Dec 4 and Dec 5 have no activity and must still appear.
        var result = await service.GetTicketTrendsAsync(
            new ReportDateRangeQueryDto
            {
                FromUtc = StartOfUtcDay(Day0),
                ToUtc = EndOfUtcDay(Day2.AddDays(2))
            },
            seed.Admin);

        Assert.True(result.Succeeded);
        var trend = result.Data!;
        Assert.Equal(5, trend.Points.Count);
        Assert.Equal(new DateOnly(2026, 12, 1), trend.Points[0].Date);

        // Day0: T-001, T-004. Day1: T-002. Day2: T-003, T-005.
        Assert.Equal(2, trend.Points[0].CreatedCount);
        Assert.Equal(1, trend.Points[1].CreatedCount);
        Assert.Equal(2, trend.Points[2].CreatedCount);
        Assert.Equal(0, trend.Points[3].CreatedCount);
        Assert.Equal(0, trend.Points[4].CreatedCount);
        Assert.Equal(5, trend.TotalCreated);

        // Only T-003 was resolved, on Day2.
        Assert.Equal(0, trend.Points[0].ResolvedCount);
        Assert.Equal(1, trend.Points[2].ResolvedCount);
        Assert.Equal(1, trend.TotalResolved);
    }

    [Fact]
    public async Task GetTicketTrendsAsync_RejectsRangesOverTheCap()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = new AdminReportService(db);

        var result = await service.GetTicketTrendsAsync(
            new ReportDateRangeQueryDto
            {
                FromUtc = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
                ToUtc = Day2
            },
            seed.Admin);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, result.ErrorKind);
    }

    [Fact]
    public async Task GetTicketTrendsAsync_NonAdmin_IsForbidden()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = new AdminReportService(db);

        var result = await service.GetTicketTrendsAsync(new ReportDateRangeQueryDto(), seed.Requester);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
    }

    [Fact]
    public async Task GetAssigneeDashboardSummaryAsync_CountsOnlyStaleOpenWork()
    {
        var seed = await SeedAsync();

        var now = DateTimeOffset.UtcNow;
        await using (var db = CreateDbContext())
        {
            // Fresh New ticket (1h old): not stale. Stale New ticket (72h old): stale.
            AddTicket(db, seed.Requester, seed.GeneralSubCategoryId, "T-010", TicketStatus.New, now.AddHours(-1), seed.Assignee);
            AddTicket(db, seed.Requester, seed.GeneralSubCategoryId, "T-011", TicketStatus.New, now.AddHours(-72), seed.Assignee);
            await db.SaveChangesAsync();
        }

        await using var readDb = CreateDbContext();
        var service = new TicketService(
            readDb,
            new NotificationService(readDb, NullLogger<NotificationService>.Instance),
            NullLogger<TicketService>.Instance);

        var result = await service.GetAssigneeDashboardSummaryAsync(
            seed.Assignee,
            default,
            inactiveBeforeUtc: now.AddHours(-24));

        Assert.True(result.Succeeded);

        // Stale open work for this assignee: T-004 (InProgress, Day0) and T-011 (New, 72h).
        // T-002 (WaitingForApproval) and T-003 (Resolved) are not action statuses and are excluded.
        Assert.Equal(2, result.Data!.StaleAssignedCount);
    }

    [Fact]
    public async Task GetAssigneeDashboardSummaryAsync_WithoutCutoff_ReportsZeroStale()
    {
        var seed = await SeedAsync();
        await using var db = CreateDbContext();
        var service = new TicketService(
            db,
            new NotificationService(db, NullLogger<NotificationService>.Instance),
            NullLogger<TicketService>.Instance);

        var result = await service.GetAssigneeDashboardSummaryAsync(seed.Assignee);

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.Data!.StaleAssignedCount);
    }
}
