using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace HelpDesk.Tests;

public sealed class TicketStatusServiceTests
{
    private static TicketStatusService CreateService(
        HelpDesk.API.Data.HelpDeskDbContext db,
        Mock<INotificationService>? notificationMock = null,
        Mock<IEmailService>? emailMock = null)
    {
        notificationMock ??= new Mock<INotificationService>();
        notificationMock
            .Setup(n => n.StageTicketNotificationsAsync(
                It.IsAny<Guid>(),
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<bool>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        emailMock ??= new Mock<IEmailService>();

        return new TicketStatusService(
            db,
            notificationMock.Object,
            emailMock.Object,
            NullLogger<TicketStatusService>.Instance,
            new HelpDesk.Tests.TestHelpers.NoOpAuditService());
    }

    [Fact]
    public async Task RequesterReopen_OwnResolvedTicket_ReturnsInProgressAndRecordsHistoryAndNotification()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req1@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "ass1@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: assignee.Id);

        var notificationMock = new Mock<INotificationService>();
        notificationMock
            .Setup(n => n.StageTicketNotificationsAsync(
                It.IsAny<Guid>(),
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<bool>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var service = CreateService(db, notificationMock);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened, Remarks = "Issue persists" },
            requester.Id);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Data);
        Assert.Equal(TicketStatus.InProgress, result.Data.Status);
        Assert.Null(result.Data.ResolvedAtUtc);

        var histories = await db.TicketStatusHistories
            .Where(h => h.TicketId == ticket.Id)
            .OrderBy(h => h.ChangedAtUtc)
            .ToListAsync();

        Assert.Equal(2, histories.Count);
        Assert.Equal(TicketStatus.Resolved, histories[0].OldStatus);
        Assert.Equal(TicketStatus.Reopened, histories[0].NewStatus);
        Assert.Equal("Issue persists", histories[0].Remarks);
        Assert.Equal(TicketStatus.Reopened, histories[1].OldStatus);
        Assert.Equal(TicketStatus.InProgress, histories[1].NewStatus);

        notificationMock.Verify(
            n => n.StageTicketNotificationsAsync(
                ticket.Id,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(assignee.Id)),
                false,
                requester.Id,
                "Ticket reopened",
                It.IsAny<string>(),
                NotificationTypes.TicketStatusChanged,
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RequesterReopen_OtherUsersResolvedTicket_ReturnsNotFound()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (owner, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "owner@example.com", AppRoles.Requester);
        var (otherRequester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "other@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            owner.Id,
            subCategory.Id,
            status: TicketStatus.Resolved);

        var service = CreateService(db);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened },
            otherRequester.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.NotFound, result.ErrorKind);

        var persisted = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticket.Id);
        Assert.Equal(TicketStatus.Resolved, persisted.Status);
    }

    [Fact]
    public async Task RequesterReopen_OwnNonResolvedTicket_ReturnsConflict()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (owner, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "owner2@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            owner.Id,
            subCategory.Id,
            status: TicketStatus.InProgress);

        var service = CreateService(db);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened },
            owner.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Conflict, result.ErrorKind);
    }

    [Fact]
    public async Task RequesterStatusChange_NonReopenStatus_ReturnsForbidden()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (owner, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "owner3@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            owner.Id,
            subCategory.Id,
            status: TicketStatus.InProgress);

        var service = CreateService(db);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Resolved },
            owner.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
    }

    [Fact]
    public async Task AdminOrAssignee_DisallowedTransition_ReturnsConflictWithoutChangingStatus()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (owner, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "owner4@example.com", AppRoles.Requester);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            owner.Id,
            subCategory.Id,
            status: TicketStatus.New);

        var service = CreateService(db);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Resolved },
            admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Conflict, result.ErrorKind);

        var persisted = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticket.Id);
        Assert.Equal(TicketStatus.New, persisted.Status);
        Assert.Empty(await db.TicketStatusHistories.Where(h => h.TicketId == ticket.Id).ToListAsync());
    }

    [Fact]
    public async Task RequesterReopen_UnassignedTicket_IncludesActiveAdminsInEmailRecipients()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-reopen1@example.com", AppRoles.Requester);
        var (admin1, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-reopen1@example.com", AppRoles.Admin);
        var (admin2, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-reopen2@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: null);

        IReadOnlyCollection<Guid>? capturedRecipients = null;
        Guid? capturedExcluded = null;
        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendTicketStatusChangedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                TicketStatus.InProgress,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                requester.Id,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, TicketStatus, IReadOnlyCollection<Guid>, Guid?, CancellationToken>(
                (_, _, _, recipients, excluded, _) =>
                {
                    capturedRecipients = recipients;
                    capturedExcluded = excluded;
                })
            .Returns(Task.CompletedTask);

        var service = CreateService(db, emailMock: emailMock);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened, Remarks = "Still unresolved" },
            requester.Id);

        Assert.True(result.Succeeded);
        Assert.NotNull(capturedRecipients);
        Assert.Contains(admin1.Id, capturedRecipients!);
        Assert.Contains(admin2.Id, capturedRecipients!);
        Assert.Equal(requester.Id, capturedExcluded);
    }

    [Fact]
    public async Task RequesterReopen_UnassignedTicket_ExcludesInactiveAdminsFromEmailRecipients()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-reopen2@example.com", AppRoles.Requester);
        var (activeAdmin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-active@example.com", AppRoles.Admin, isActive: true);
        var (inactiveAdmin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-inactive@example.com", AppRoles.Admin, isActive: false);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: null);

        IReadOnlyCollection<Guid>? capturedRecipients = null;
        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendTicketStatusChangedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                TicketStatus.InProgress,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                requester.Id,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, TicketStatus, IReadOnlyCollection<Guid>, Guid?, CancellationToken>(
                (_, _, _, recipients, _, _) => capturedRecipients = recipients)
            .Returns(Task.CompletedTask);

        var service = CreateService(db, emailMock: emailMock);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened },
            requester.Id);

        Assert.True(result.Succeeded);
        Assert.NotNull(capturedRecipients);
        Assert.Contains(activeAdmin.Id, capturedRecipients!);
        Assert.DoesNotContain(inactiveAdmin.Id, capturedRecipients!);
    }

    [Fact]
    public async Task RequesterReopen_UnassignedTicket_ProducesNoDuplicateEmailRecipients()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-reopen3@example.com", AppRoles.Requester);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-dup@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: null);

        IReadOnlyCollection<Guid>? capturedRecipients = null;
        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendTicketStatusChangedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                TicketStatus.InProgress,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                requester.Id,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, TicketStatus, IReadOnlyCollection<Guid>, Guid?, CancellationToken>(
                (_, _, _, recipients, _, _) => capturedRecipients = recipients)
            .Returns(Task.CompletedTask);

        var service = CreateService(db, emailMock: emailMock);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened },
            requester.Id);

        Assert.True(result.Succeeded);
        Assert.NotNull(capturedRecipients);
        Assert.Equal(capturedRecipients!.Distinct().Count(), capturedRecipients.Count);
        Assert.Equal(1, capturedRecipients.Count(id => id == admin.Id));
    }

    [Fact]
    public async Task RequesterReopen_AssignedTicket_DoesNotBroadcastToUnrelatedAdmins()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-reopen4@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg-reopen4@example.com", AppRoles.Assignee);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-reopen4@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: assignee.Id);

        IReadOnlyCollection<Guid>? capturedRecipients = null;
        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendTicketStatusChangedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                TicketStatus.InProgress,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                requester.Id,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, TicketStatus, IReadOnlyCollection<Guid>, Guid?, CancellationToken>(
                (_, _, _, recipients, _, _) => capturedRecipients = recipients)
            .Returns(Task.CompletedTask);

        var service = CreateService(db, emailMock: emailMock);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened },
            requester.Id);

        Assert.True(result.Succeeded);
        Assert.NotNull(capturedRecipients);
        Assert.Contains(assignee.Id, capturedRecipients!);
        Assert.DoesNotContain(admin.Id, capturedRecipients!);
    }

    [Fact]
    public async Task RequesterReopen_UnassignedTicketWithNoActiveAdmins_SucceedsWithoutAdminRecipients()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-reopen5@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: null);

        IReadOnlyCollection<Guid>? capturedRecipients = null;
        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendTicketStatusChangedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                TicketStatus.InProgress,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                requester.Id,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, TicketStatus, IReadOnlyCollection<Guid>, Guid?, CancellationToken>(
                (_, _, _, recipients, _, _) => capturedRecipients = recipients)
            .Returns(Task.CompletedTask);

        var service = CreateService(db, emailMock: emailMock);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened },
            requester.Id);

        Assert.True(result.Succeeded);
        Assert.NotNull(capturedRecipients);
        Assert.Single(capturedRecipients!);
        Assert.Contains(requester.Id, capturedRecipients!);
    }

    [Fact]
    public async Task UpdateTicketStatus_PostCommitEmailDispatch_UsesCancellationTokenNone()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-ct@example.com", AppRoles.Requester);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-ct@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: null);

        using var cts = new CancellationTokenSource();
        CancellationToken? capturedEmailToken = null;
        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendTicketStatusChangedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                TicketStatus.InProgress,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                requester.Id,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, TicketStatus, IReadOnlyCollection<Guid>, Guid?, CancellationToken>(
                (_, _, _, _, _, ct) =>
                {
                    cts.Cancel();
                    capturedEmailToken = ct;
                })
            .Returns(Task.CompletedTask);

        var service = CreateService(db, emailMock: emailMock);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened },
            requester.Id,
            cts.Token);

        Assert.True(result.Succeeded);
        Assert.True(cts.IsCancellationRequested);
        Assert.NotNull(capturedEmailToken);
        Assert.Equal(CancellationToken.None, capturedEmailToken!.Value);
        Assert.False(capturedEmailToken.Value.IsCancellationRequested);
    }
}
