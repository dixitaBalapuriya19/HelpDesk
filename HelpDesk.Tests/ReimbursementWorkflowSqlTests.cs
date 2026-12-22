using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Approvals;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using HelpDesk.API.Services.Interfaces;

namespace HelpDesk.Tests;

/// <summary>
/// Live SQL Server tests for the reimbursement approval workflow: Admin-only decisions, duplicate decision
/// prevention, self-approval blocking, approved-amount validation, ticket status effects and history visibility.
/// Runs against a temporary database that is deleted afterwards.
/// </summary>
public sealed class ReimbursementWorkflowSqlTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly string _connectionString =
        SqlTestConnection.Create($"HelpDesk_ReimbWorkflow_{Guid.NewGuid():N}");

    private Guid _admin;
    private Guid _requester;
    private Guid _otherRequester;
    private Guid _assignee;
    private Guid _pendingApprovalId;
    private Guid _ticketId;
    private Guid _selfTicketId;
    private Guid _selfApprovalId;

    public async Task InitializeAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
        await SeedAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.EnsureDeletedAsync();
    }

    private HelpDeskDbContext CreateDbContext() => new(
        new DbContextOptionsBuilder<HelpDeskDbContext>().UseSqlServer(_connectionString).Options);

    private ApprovalService CreateApprovalService(HelpDeskDbContext db) =>
        new(db, new NotificationService(db, NullLogger<NotificationService>.Instance),
            new Mock<IEmailService>().Object, NullLogger<ApprovalService>.Instance, new NoOpAuditService());

    private ReimbursementService CreateReimbursementService(HelpDeskDbContext db) =>
        new(db, new NotificationService(db, NullLogger<NotificationService>.Instance),
            NullLogger<ReimbursementService>.Instance, new NoOpAuditService());

    private static ApprovalDecisionRequestDto Approve(decimal? amount) => new()
    {
        Decision = ApprovalStatus.Approved,
        ApprovalRemarks = "Checked",
        ApprovedAmount = amount
    };

    private static ApprovalDecisionRequestDto Reject() => new()
    {
        Decision = ApprovalStatus.Rejected,
        ApprovalRemarks = "Not eligible",
        ApprovedAmount = null
    };

    private async Task SeedAsync()
    {
        await using var db = CreateDbContext();

        _admin = await CreateUserAsync(db, "admin@example.com", AppRoles.Admin);
        _requester = await CreateUserAsync(db, "requester@example.com", AppRoles.Requester);
        _otherRequester = await CreateUserAsync(db, "other@example.com", AppRoles.Requester);
        _assignee = await CreateUserAsync(db, "assignee@example.com", AppRoles.Assignee);

        var category = new Category { Id = Guid.NewGuid(), Name = "Finance & Payroll", CreatedAtUtc = Now, IsActive = true };
        var sub = new SubCategory
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Name = "Expense Reimbursement",
            DefaultPriority = TicketPriority.High,
            CreatedAtUtc = Now,
            IsActive = true
        };
        db.Categories.Add(category);
        db.SubCategories.Add(sub);
        await db.SaveChangesAsync();

        // Ticket owned by a requester, waiting for an Admin decision on a 500.00 reimbursement.
        _ticketId = AddTicket(db, _requester, sub.Id, "RW-001", _assignee);
        AddReimbursement(db, _ticketId, 500m);
        _pendingApprovalId = AddPendingApproval(db, _ticketId, _assignee);

        // Ticket whose requester is itself an Admin, to exercise self-approval blocking.
        _selfTicketId = AddTicket(db, _admin, sub.Id, "RW-002", _assignee);
        AddReimbursement(db, _selfTicketId, 100m);
        _selfApprovalId = AddPendingApproval(db, _selfTicketId, _assignee);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task AdminApproval_WithinRequestedAmount_RecordsDecisionAndMovesTicketToInProgress()
    {
        await using var db = CreateDbContext();
        var result = await CreateApprovalService(db).DecideApprovalAsync(_pendingApprovalId, Approve(400m), _admin);

        Assert.True(result.Succeeded, result.ErrorMessage);
        await using var verify = CreateDbContext();
        var approval = await verify.Approvals.AsNoTracking().SingleAsync(a => a.Id == _pendingApprovalId);
        var ticket = await verify.Tickets.AsNoTracking().SingleAsync(t => t.Id == _ticketId);
        Assert.Equal(ApprovalStatus.Approved, approval.ApprovalStatus);
        Assert.Equal(_admin, approval.DecidedByUserId);
        Assert.NotNull(approval.DecidedAtUtc);
        Assert.Equal(TicketStatus.InProgress, ticket.Status);
        var reimbursement = await verify.ReimbursementDetails.AsNoTracking().SingleAsync(r => r.TicketId == _ticketId);
        Assert.Equal(400m, reimbursement.ApprovedAmount);
    }

    [Fact]
    public async Task DuplicateDecision_OnAlreadyDecidedApproval_IsRejectedAndDoesNotChangeTheRecord()
    {
        await using (var db = CreateDbContext())
        {
            var first = await CreateApprovalService(db).DecideApprovalAsync(_pendingApprovalId, Reject(), _admin);
            Assert.True(first.Succeeded, first.ErrorMessage);
        }

        await using var second = CreateDbContext();
        var result = await CreateApprovalService(second).DecideApprovalAsync(_pendingApprovalId, Approve(300m), _admin);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, result.ErrorKind);
        await using var verify = CreateDbContext();
        var approval = await verify.Approvals.AsNoTracking().SingleAsync(a => a.Id == _pendingApprovalId);
        Assert.Equal(ApprovalStatus.Rejected, approval.ApprovalStatus);
    }

    [Theory]
    [InlineData("assignee")]
    [InlineData("requester")]
    public async Task NonAdmin_CannotApproveOrReject(string who)
    {
        var actor = who == "assignee" ? _assignee : _requester;
        await using var db = CreateDbContext();

        var result = await CreateApprovalService(db).DecideApprovalAsync(_pendingApprovalId, Approve(100m), actor);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
        await using var verify = CreateDbContext();
        var approval = await verify.Approvals.AsNoTracking().SingleAsync(a => a.Id == _pendingApprovalId);
        Assert.Equal(ApprovalStatus.Pending, approval.ApprovalStatus);
    }

    [Fact]
    public async Task Admin_CannotApproveOwnRequest()
    {
        await using var db = CreateDbContext();

        var result = await CreateApprovalService(db).DecideApprovalAsync(_selfApprovalId, Approve(50m), _admin);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
    }

    [Fact]
    public async Task ApprovedAmount_GreaterThanRequested_IsRejected()
    {
        await using var db = CreateDbContext();

        var result = await CreateApprovalService(db).DecideApprovalAsync(_pendingApprovalId, Approve(500.01m), _admin);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, result.ErrorKind);
        await using var verify = CreateDbContext();
        var approval = await verify.Approvals.AsNoTracking().SingleAsync(a => a.Id == _pendingApprovalId);
        Assert.Equal(ApprovalStatus.Pending, approval.ApprovalStatus);
    }

    [Fact]
    public async Task Requester_SeesReimbursementOfOwnTicket_ButUnrelatedRequesterDoesNot()
    {
        await using var db = CreateDbContext();
        var service = CreateReimbursementService(db);

        var owner = await service.GetReimbursementByTicketIdAsync(_ticketId, _requester);
        var other = await service.GetReimbursementByTicketIdAsync(_ticketId, _otherRequester);

        Assert.True(owner.Succeeded, owner.ErrorMessage);
        Assert.Equal(500m, owner.Data!.RequestedAmount);
        Assert.False(other.Succeeded);
        Assert.Equal(TicketOperationErrorKind.NotFound, other.ErrorKind);
    }

    private static Guid AddTicket(HelpDeskDbContext db, Guid requesterId, Guid subCategoryId, string number, Guid assigneeId)
    {
        var id = Guid.NewGuid();
        db.Tickets.Add(new Ticket
        {
            Id = id,
            TicketNumber = number,
            Title = $"Ticket {number}",
            Description = "Reimbursement workflow test",
            RequesterId = requesterId,
            SubCategoryId = subCategoryId,
            Priority = TicketPriority.High,
            Status = TicketStatus.WaitingForApproval,
            AssignedToId = assigneeId,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now
        });
        return id;
    }

    private static void AddReimbursement(HelpDeskDbContext db, Guid ticketId, decimal requested)
    {
        db.ReimbursementDetails.Add(new ReimbursementDetail
        {
            Id = Guid.NewGuid(),
            TicketId = ticketId,
            RequestedAmount = requested,
            ApprovedAmount = null,
            ExpenseDescription = "Travel",
            ExpenseDate = Now.AddDays(-2),
            CreatedAtUtc = Now
        });
    }

    private static Guid AddPendingApproval(HelpDeskDbContext db, Guid ticketId, Guid requestedBy)
    {
        var id = Guid.NewGuid();
        db.Approvals.Add(new Approval
        {
            Id = id,
            TicketId = ticketId,
            RequestedByUserId = requestedBy,
            ApprovalStatus = ApprovalStatus.Pending,
            RequestedAtUtc = Now
        });
        return id;
    }

    private static async Task<Guid> CreateUserAsync(HelpDeskDbContext db, string email, string roleName)
    {
        var normalized = roleName.ToUpperInvariant();
        var role = await db.Roles.FirstOrDefaultAsync(r => r.NormalizedName == normalized);
        if (role is null)
        {
            role = new IdentityRole<Guid> { Id = Guid.NewGuid(), Name = roleName, NormalizedName = normalized };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
        }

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
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();
        return user.Id;
    }
}
