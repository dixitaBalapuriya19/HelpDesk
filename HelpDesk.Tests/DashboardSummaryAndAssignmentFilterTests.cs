using System.Reflection;
using HelpDesk.API.Constants;
using HelpDesk.API.Controllers;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace HelpDesk.Tests;

public sealed class DashboardSummaryAndAssignmentFilterTests
{
    private static TicketService CreateTicketService(HelpDesk.API.Data.HelpDeskDbContext db) =>
        new(
            db,
            new NotificationService(db, NullLogger<NotificationService>.Instance),
            NullLogger<TicketService>.Instance);

    [Fact]
    public async Task GetRequesterDashboardSummaryAsync_Over100Tickets_ReturnsExactServerSideAggregatesAndBoundedRecent()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req105@example.com", AppRoles.Requester);
        var (otherRequester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "reqother@example.com", AppRoles.Requester);
        var (category, generalSub) = await TestDbContextFactory.SeedCategoryAsync(db, "Finance & Payroll", "Salary Slip", TicketPriority.Medium);
        var reimbSub = new SubCategory
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Name = "Expense Reimbursement",
            DefaultPriority = TicketPriority.High,
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        db.SubCategories.Add(reimbSub);
        await db.SaveChangesAsync();

        var baseTime = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 105; i++)
        {
            var status = i switch
            {
                < 20 => TicketStatus.Resolved,
                < 50 => TicketStatus.InProgress,
                < 60 => TicketStatus.WaitingForApproval,
                < 65 => TicketStatus.Blocked,
                _ => TicketStatus.New
            };
            var priority = i < 30 ? TicketPriority.Critical : TicketPriority.Medium;
            var subId = i < 15 ? reimbSub.Id : generalSub.Id;

            db.Tickets.Add(new Ticket
            {
                Id = Guid.NewGuid(),
                TicketNumber = $"HD-REQ-{i:D3}",
                Title = $"Requester Ticket {i}",
                Description = "Test description",
                RequesterId = requester.Id,
                SubCategoryId = subId,
                Priority = priority,
                Status = status,
                CreatedAtUtc = baseTime.AddMinutes(i),
                UpdatedAtUtc = baseTime.AddMinutes(i)
            });
        }

        // Other requester's ticket must never be included.
        db.Tickets.Add(new Ticket
        {
            Id = Guid.NewGuid(),
            TicketNumber = "HD-OTHER-001",
            Title = "Other requester ticket",
            Description = "Should be excluded",
            RequesterId = otherRequester.Id,
            SubCategoryId = generalSub.Id,
            Priority = TicketPriority.Critical,
            Status = TicketStatus.New,
            CreatedAtUtc = baseTime.AddDays(5)
        });
        await db.SaveChangesAsync();

        var service = CreateTicketService(db);
        var result = await service.GetRequesterDashboardSummaryAsync(requester.Id);

        Assert.True(result.Succeeded);
        var summary = result.Data!;
        Assert.Equal(105, summary.TotalTickets);
        Assert.Equal(85, summary.OpenCount);
        Assert.Equal(30, summary.InProgressCount);
        Assert.Equal(20, summary.ResolvedCount);
        Assert.Equal(15, summary.ReimbursementCount);
        Assert.Equal(10, summary.WaitingApprovalCount);
        Assert.Equal(30, summary.HighPriorityCount);
        Assert.Equal(5, summary.AttentionCount);
        Assert.Equal(6, summary.RecentTickets.Count);
        Assert.Equal("HD-REQ-104", summary.RecentTickets[0].TicketNumber);
        Assert.Equal("HD-REQ-099", summary.RecentTickets[5].TicketNumber);
        Assert.Equal(105, summary.StatusCounts.Sum(s => s.Count));
        Assert.Equal(105, summary.PriorityCounts.Sum(p => p.Count));
    }

    [Fact]
    public async Task GetRequesterDashboardSummaryAsync_EmptyAndAuthorization_WorkCorrectly()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-empty@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee-no-req@example.com", AppRoles.Assignee);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-no-req@example.com", AppRoles.Admin);

        var service = CreateTicketService(db);

        var emptyResult = await service.GetRequesterDashboardSummaryAsync(requester.Id);
        Assert.True(emptyResult.Succeeded);
        Assert.Equal(0, emptyResult.Data!.TotalTickets);
        Assert.Empty(emptyResult.Data.RecentTickets);
        Assert.Empty(emptyResult.Data.StatusCounts);

        var assigneeDenied = await service.GetRequesterDashboardSummaryAsync(assignee.Id);
        Assert.False(assigneeDenied.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, assigneeDenied.ErrorKind);

        var adminDenied = await service.GetRequesterDashboardSummaryAsync(admin.Id);
        Assert.False(adminDenied.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, adminDenied.ErrorKind);

        var method = typeof(TicketsController).GetMethod(nameof(TicketsController.GetRequesterSummary))!;
        var authAttr = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);
        Assert.Equal(AppRoles.Requester, authAttr!.Roles);
    }

    [Fact]
    public async Task GetAssigneeDashboardSummaryAsync_Over100Tickets_ReturnsExactTotalsAndEnforcesIsolation()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-asgsum@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg105@example.com", AppRoles.Assignee);
        var (otherAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asgother@example.com", AppRoles.Assignee);
        var (_, sub) = await TestDbContextFactory.SeedCategoryAsync(db);

        var baseTime = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 105; i++)
        {
            var status = i switch
            {
                < 25 => TicketStatus.Resolved,
                < 60 => TicketStatus.InProgress,
                < 80 => TicketStatus.Reopened,
                _ => TicketStatus.New
            };
            var priority = i switch
            {
                < 10 => TicketPriority.Critical,
                < 30 => TicketPriority.High,
                < 70 => TicketPriority.Medium,
                _ => TicketPriority.Low
            };

            db.Tickets.Add(new Ticket
            {
                Id = Guid.NewGuid(),
                TicketNumber = $"HD-ASG-{i:D3}",
                Title = $"Assigned Ticket {i}",
                Description = "Assigned test",
                RequesterId = requester.Id,
                AssignedToId = assignee.Id,
                SubCategoryId = sub.Id,
                Priority = priority,
                Status = status,
                CreatedAtUtc = baseTime.AddMinutes(i),
                UpdatedAtUtc = baseTime.AddMinutes(i)
            });
        }

        // Unassigned & other-assignee tickets must be excluded.
        db.Tickets.Add(new Ticket
        {
            Id = Guid.NewGuid(),
            TicketNumber = "HD-UNASG-1",
            Title = "Unassigned",
            Description = "Excluded",
            RequesterId = requester.Id,
            AssignedToId = null,
            SubCategoryId = sub.Id,
            Priority = TicketPriority.Critical,
            Status = TicketStatus.New,
            CreatedAtUtc = baseTime.AddDays(1)
        });
        db.Tickets.Add(new Ticket
        {
            Id = Guid.NewGuid(),
            TicketNumber = "HD-OTHER-ASG",
            Title = "Other assignee",
            Description = "Excluded",
            RequesterId = requester.Id,
            AssignedToId = otherAssignee.Id,
            SubCategoryId = sub.Id,
            Priority = TicketPriority.Critical,
            Status = TicketStatus.New,
            CreatedAtUtc = baseTime.AddDays(1)
        });
        await db.SaveChangesAsync();

        var service = CreateTicketService(db);
        var result = await service.GetAssigneeDashboardSummaryAsync(assignee.Id);

        Assert.True(result.Succeeded);
        var summary = result.Data!;
        Assert.Equal(105, summary.TotalAssignedCount);
        Assert.Equal(80, summary.OpenAssignedCount);
        Assert.Equal(45, summary.NewOrReopenedCount);
        Assert.Equal(35, summary.InProgressCount);
        Assert.Equal(25, summary.ResolvedCount);
        // First 25 are Resolved (10 Critical + 15 High), so Open Critical = 0, Open High = 5, Open Medium = 40, Open Low = 35
        Assert.Equal(0, summary.OpenCriticalCount);
        Assert.Equal(5, summary.OpenHighCount);
        Assert.Equal(40, summary.OpenMediumCount);
        Assert.Equal(35, summary.OpenLowCount);
        Assert.Equal(10, summary.RecentAssignedTickets.Count);
        Assert.All(summary.RecentAssignedTickets, t => Assert.Equal(TicketPriority.Critical, t.Priority));
        Assert.Equal("HD-ASG-009", summary.RecentAssignedTickets[0].TicketNumber);

        var requesterDenied = await service.GetAssigneeDashboardSummaryAsync(requester.Id);
        Assert.False(requesterDenied.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, requesterDenied.ErrorKind);

        var emptyOther = await service.GetAssigneeDashboardSummaryAsync(otherAssignee.Id);
        Assert.True(emptyOther.Succeeded);
        Assert.Equal(1, emptyOther.Data!.TotalAssignedCount);

        var method = typeof(TicketsController).GetMethod(nameof(TicketsController.GetAssigneeSummary))!;
        var authAttr = method.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authAttr);
        Assert.Equal(AppRoles.Assignee, authAttr!.Roles);
    }

    [Fact]
    public async Task GetTicketsAsync_AssignmentStateFilter_FiltersBeforeCountAndPagination_AndPreservesOmittedBehavior()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-filter@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-filter@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg-filter@example.com", AppRoles.Assignee);
        var (_, sub) = await TestDbContextFactory.SeedCategoryAsync(db);

        var baseTime = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        // Seed 5 newest Assigned tickets and 15 older Unassigned tickets (20 total).
        for (var i = 0; i < 15; i++)
        {
            db.Tickets.Add(new Ticket
            {
                Id = Guid.NewGuid(),
                TicketNumber = $"HD-U-{i:D2}",
                Title = $"Unassigned {i}",
                Description = "Desc",
                RequesterId = requester.Id,
                AssignedToId = null,
                SubCategoryId = sub.Id,
                Priority = TicketPriority.Medium,
                Status = TicketStatus.New,
                CreatedAtUtc = baseTime.AddMinutes(i)
            });
        }

        for (var i = 0; i < 5; i++)
        {
            db.Tickets.Add(new Ticket
            {
                Id = Guid.NewGuid(),
                TicketNumber = $"HD-A-{i:D2}",
                Title = $"Assigned {i}",
                Description = "Desc",
                RequesterId = requester.Id,
                AssignedToId = assignee.Id,
                SubCategoryId = sub.Id,
                Priority = TicketPriority.High,
                Status = TicketStatus.InProgress,
                CreatedAtUtc = baseTime.AddMinutes(100 + i)
            });
        }
        await db.SaveChangesAsync();

        var service = CreateTicketService(db);

        // Unassigned page 1 (pageSize 10) -> TotalCount 15, TotalPages 2, all items unassigned
        var unassignedP1 = await service.GetTicketsAsync(new TicketQueryParametersDto
        {
            AssignmentState = TicketAssignmentStateFilter.Unassigned,
            Page = 1,
            PageSize = 10
        }, admin.Id);
        Assert.True(unassignedP1.Succeeded);
        Assert.Equal(15, unassignedP1.Data!.TotalCount);
        Assert.Equal(2, unassignedP1.Data.TotalPages);
        Assert.Equal(10, unassignedP1.Data.Items.Count);
        Assert.All(unassignedP1.Data.Items, t => Assert.Null(t.AssignedToId));
        Assert.Equal("HD-U-14", unassignedP1.Data.Items[0].TicketNumber);

        // Unassigned page 2 -> 5 remaining items
        var unassignedP2 = await service.GetTicketsAsync(new TicketQueryParametersDto
        {
            AssignmentState = TicketAssignmentStateFilter.Unassigned,
            Page = 2,
            PageSize = 10
        }, admin.Id);
        Assert.True(unassignedP2.Succeeded);
        Assert.Equal(15, unassignedP2.Data!.TotalCount);
        Assert.Equal(5, unassignedP2.Data.Items.Count);

        // Assigned -> TotalCount 5, all items assigned
        var assignedRes = await service.GetTicketsAsync(new TicketQueryParametersDto
        {
            AssignmentState = TicketAssignmentStateFilter.Assigned,
            Page = 1,
            PageSize = 10
        }, admin.Id);
        Assert.True(assignedRes.Succeeded);
        Assert.Equal(5, assignedRes.Data!.TotalCount);
        Assert.All(assignedRes.Data.Items, t => Assert.Equal(assignee.Id, t.AssignedToId));

        // Omitted filter -> all 20 tickets
        var allRes = await service.GetTicketsAsync(new TicketQueryParametersDto { Page = 1, PageSize = 10 }, admin.Id);
        Assert.True(allRes.Succeeded);
        Assert.Equal(20, allRes.Data!.TotalCount);

        // Invalid enum value -> BadRequest
        var invalidRes = await service.GetTicketsAsync(new TicketQueryParametersDto
        {
            AssignmentState = (TicketAssignmentStateFilter)999
        }, admin.Id);
        Assert.False(invalidRes.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, invalidRes.ErrorKind);
    }
}
