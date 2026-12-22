using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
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

public sealed class TicketAssignmentPolicyAndEmailTests
{
    private static ServiceProvider BuildInMemoryEmailProvider(
        string dbName,
        Mock<ISmtpEmailSender> smtpMock)
    {
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options =>
            options.UseInMemoryDatabase(dbName)
                   .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        services.AddSingleton(smtpMock.Object);
        services.AddSingleton(Options.Create(new EmailOptions
        {
            Enabled = true,
            Host = "smtp.example.com",
            Port = 587,
            FromAddress = "noreply@helpdesk.local",
            FromName = "HelpDesk Support",
            MaxRetries = 0
        }));
        services.AddScoped<IEmailService, EmailService>();
        services.AddLogging();
        return services.BuildServiceProvider();
    }

    private static Mock<INotificationService> CreateNotificationMock()
    {
        var mock = new Mock<INotificationService>();
        mock.Setup(n => n.StageTicketNotificationsAsync(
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
        return mock;
    }

    private static TicketAssignmentService CreateAssignmentService(
        HelpDeskDbContext db,
        IEmailService emailService,
        Mock<INotificationService>? notificationMock = null)
    {
        notificationMock ??= CreateNotificationMock();
        return new TicketAssignmentService(
            db,
            notificationMock.Object,
            emailService,
            NullLogger<TicketAssignmentService>.Instance,
            new HelpDesk.Tests.TestHelpers.NoOpAuditService());
    }

    private static async Task SeedEligibilityAsync(
        HelpDeskDbContext db,
        Guid assigneeId,
        Guid subCategoryId,
        bool isAvailable = true)
    {
        db.AssigneeCategoryMappings.Add(new AssigneeCategoryMapping
        {
            Id = Guid.NewGuid(),
            AssigneeId = assigneeId,
            SubCategoryId = subCategoryId,
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        db.AssigneeAvailabilities.Add(new AssigneeAvailability
        {
            Id = Guid.NewGuid(),
            AssigneeId = assigneeId,
            IsAvailable = isAvailable,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ResolvedTicket_CanBeManuallyAssigned_Reassigned_AndUnassigned_AndRemainsResolved()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-res@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-res@example.com", AppRoles.Requester);
        var (assignee1, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg1-res@example.com", AppRoles.Assignee);
        var (assignee2, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg2-res@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);

        await SeedEligibilityAsync(db, assignee1.Id, subCategory.Id, isAvailable: true);
        await SeedEligibilityAsync(db, assignee2.Id, subCategory.Id, isAvailable: true);

        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: null);

        var emailMock = new Mock<IEmailService>();
        var service = CreateAssignmentService(db, emailMock.Object);

        // 1. Manual assign on Resolved ticket
        var assignResult = await service.AssignTicketManuallyAsync(
            ticket.Id,
            assignee1.Id,
            admin.Id,
            "Post-resolution audit");

        Assert.True(assignResult.Succeeded);
        Assert.Equal(assignee1.Id, assignResult.Data!.AssignedToId);
        var afterAssign = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticket.Id);
        Assert.Equal(TicketStatus.Resolved, afterAssign.Status);

        // 2. Reassign on Resolved ticket
        var reassignResult = await service.AssignTicketManuallyAsync(
            ticket.Id,
            assignee2.Id,
            admin.Id,
            "Handover");

        Assert.True(reassignResult.Succeeded);
        Assert.Equal(assignee2.Id, reassignResult.Data!.AssignedToId);
        var afterReassign = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticket.Id);
        Assert.Equal(TicketStatus.Resolved, afterReassign.Status);

        // 3. Unassign on Resolved ticket
        var unassignResult = await service.UnassignTicketAsync(
            ticket.Id,
            admin.Id,
            "Cleared");

        Assert.True(unassignResult.Succeeded);
        Assert.Null(unassignResult.Data!.AssignedToId);
        var afterUnassign = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticket.Id);
        Assert.Equal(TicketStatus.Resolved, afterUnassign.Status);
    }

    [Fact]
    public async Task ResolvedTicket_StillEnforcesAdminAuthorizationAndAssigneeEligibility()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-auth@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-auth@example.com", AppRoles.Requester);
        var (unmappedAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg-unmapped@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);

        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: null);

        var service = CreateAssignmentService(db, new Mock<IEmailService>().Object);

        // Non-admin cannot assign
        var nonAdminResult = await service.AssignTicketManuallyAsync(
            ticket.Id,
            unmappedAssignee.Id,
            requester.Id);
        Assert.False(nonAdminResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, nonAdminResult.ErrorKind);

        // Unmapped assignee is rejected even on Resolved ticket
        var ineligibleResult = await service.AssignTicketManuallyAsync(
            ticket.Id,
            unmappedAssignee.Id,
            admin.Id);
        Assert.False(ineligibleResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, ineligibleResult.ErrorKind);
    }

    [Fact]
    public async Task UnassignTicket_SendsEmailToPreviousAssigneeAndRequester_ExcludesActiveAdmins()
    {
        var dbName = $"UnassignEmail_{Guid.NewGuid():N}";
        var sentTo = new List<string>();
        var sentSubjects = new List<string>();
        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) =>
            {
                sentTo.AddRange(msg.To.Mailboxes.Select(m => m.Address));
                sentSubjects.Add(msg.Subject ?? string.Empty);
            })
            .Returns(Task.CompletedTask);

        await using var sp = BuildInMemoryEmailProvider(dbName, smtpMock);

        Guid adminId;
        Guid ticketId;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (actingAdmin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "acting-admin@example.com", AppRoles.Admin);
            await TestDbContextFactory.SeedUserWithRoleAsync(db, "other-admin@example.com", AppRoles.Admin);
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "requester-unassign@example.com", AppRoles.Requester);
            var (prevAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "prev-assignee@example.com", AppRoles.Assignee);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(
                db,
                requester.Id,
                subCategory.Id,
                status: TicketStatus.InProgress,
                assignedToId: prevAssignee.Id);

            adminId = actingAdmin.Id;
            ticketId = ticket.Id;

            var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
            var service = CreateAssignmentService(db, emailService);
            var result = await service.UnassignTicketAsync(
                ticketId,
                adminId,
                "Rebalancing");

            Assert.True(result.Succeeded);
            Assert.True(result.Data!.AssignmentChanged);
        }

        Assert.Equal(2, sentTo.Count);
        Assert.Contains("prev-assignee@example.com", sentTo);
        Assert.Contains("requester-unassign@example.com", sentTo);
        Assert.DoesNotContain("other-admin@example.com", sentTo);
        Assert.DoesNotContain("acting-admin@example.com", sentTo);
        Assert.All(sentSubjects, s => Assert.Contains("Unassigned", s));

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var logs = await verifyDb.EmailLogs.Where(l => l.TicketId == ticketId).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, l =>
        {
            Assert.Equal(EmailTypes.TicketUnassigned, l.EmailType);
            Assert.Equal(EmailStatus.Sent, l.Status);
        });
    }

    [Fact]
    public async Task UnassignTicket_DeduplicatesRecipientsWithSameEmailOrSameUser()
    {
        var dbName = $"UnassignDup_{Guid.NewGuid():N}";
        var sentTo = new List<string>();
        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) => sentTo.AddRange(msg.To.Mailboxes.Select(m => m.Address)))
            .Returns(Task.CompletedTask);

        await using var sp = BuildInMemoryEmailProvider(dbName, smtpMock);

        Guid ticketId;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-dup2@example.com", AppRoles.Admin);
            var (dualUser, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "shared@example.com", AppRoles.Requester);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(
                db,
                dualUser.Id,
                subCategory.Id,
                status: TicketStatus.InProgress,
                assignedToId: dualUser.Id);
            ticketId = ticket.Id;

            var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
            var service = CreateAssignmentService(db, emailService);
            var result = await service.UnassignTicketAsync(ticketId, admin.Id);
            Assert.True(result.Succeeded);
        }

        Assert.Single(sentTo);
        Assert.Equal("shared@example.com", sentTo[0]);

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var logs = await verifyDb.EmailLogs.Where(l => l.TicketId == ticketId).ToListAsync();
        Assert.Single(logs);
    }

    [Fact]
    public async Task UnassignTicket_MissingRecipientEmail_HandledSafely()
    {
        var dbName = $"UnassignMissingEmail_{Guid.NewGuid():N}";
        var sentTo = new List<string>();
        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) => sentTo.AddRange(msg.To.Mailboxes.Select(m => m.Address)))
            .Returns(Task.CompletedTask);

        await using var sp = BuildInMemoryEmailProvider(dbName, smtpMock);

        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-miss@example.com", AppRoles.Admin);
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-valid@example.com", AppRoles.Requester);
            var (prevAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "noemail-asg@example.com", AppRoles.Assignee);
            prevAssignee.Email = null;
            prevAssignee.NormalizedEmail = null;
            await db.SaveChangesAsync();

            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(
                db,
                requester.Id,
                subCategory.Id,
                status: TicketStatus.InProgress,
                assignedToId: prevAssignee.Id);

            var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
            var service = CreateAssignmentService(db, emailService);
            var result = await service.UnassignTicketAsync(ticket.Id, admin.Id);
            Assert.True(result.Succeeded);
        }

        Assert.Single(sentTo);
        Assert.Equal("req-valid@example.com", sentTo[0]);
    }

    [Fact]
    public async Task UnassignTicket_SmtpFailure_DoesNotUndoUnassignment_AndRecordsFailedEmailLogs()
    {
        var dbName = $"UnassignSmtpFail_{Guid.NewGuid():N}";
        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP unavailable"));

        await using var sp = BuildInMemoryEmailProvider(dbName, smtpMock);

        Guid ticketId;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-fail@example.com", AppRoles.Admin);
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-fail@example.com", AppRoles.Requester);
            var (prevAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg-fail@example.com", AppRoles.Assignee);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(
                db,
                requester.Id,
                subCategory.Id,
                status: TicketStatus.InProgress,
                assignedToId: prevAssignee.Id);
            ticketId = ticket.Id;

            var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
            var service = CreateAssignmentService(db, emailService);
            var result = await service.UnassignTicketAsync(ticketId, admin.Id);
            Assert.True(result.Succeeded);
            Assert.Null(result.Data!.AssignedToId);
        }

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var persistedTicket = await verifyDb.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticketId);
        Assert.Null(persistedTicket.AssignedToId);

        var logs = await verifyDb.EmailLogs.Where(l => l.TicketId == ticketId).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, l => Assert.Equal(EmailStatus.Failed, l.Status));
    }

    [Fact]
    public async Task UnassignTicket_DispatchesPostCommitWithCancellationTokenNone_AndSkipsOnPreCommitCancel()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-ct@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-ct2@example.com", AppRoles.Requester);
        var (prevAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg-ct@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.InProgress,
            assignedToId: prevAssignee.Id);

        // Pre-commit cancellation should not dispatch email
        using var preCancelCts = new CancellationTokenSource();
        preCancelCts.Cancel();
        var emailMock = new Mock<IEmailService>();
        var service = CreateAssignmentService(db, emailMock.Object);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.UnassignTicketAsync(ticket.Id, admin.Id, null, preCancelCts.Token));
        emailMock.Verify(
            e => e.SendTicketUnassignedEmailAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<Guid?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        // Post-commit dispatch must receive CancellationToken.None
        using var reqCts = new CancellationTokenSource();
        CancellationToken? capturedToken = null;
        Guid? ticketAssignedToIdDuringEmail = Guid.Empty;
        emailMock
            .Setup(e => e.SendTicketUnassignedEmailAsync(
                ticket.Id,
                ticket.TicketNumber,
                It.IsAny<IReadOnlyCollection<Guid>>(),
                admin.Id,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, string, IReadOnlyCollection<Guid>, Guid?, CancellationToken>(
                (_, _, _, _, ct) =>
                {
                    reqCts.Cancel();
                    capturedToken = ct;
                    ticketAssignedToIdDuringEmail = db.Tickets.AsNoTracking().First(t => t.Id == ticket.Id).AssignedToId;
                })
            .Returns(Task.CompletedTask);

        var result = await service.UnassignTicketAsync(ticket.Id, admin.Id, null, reqCts.Token);
        Assert.True(result.Succeeded);
        Assert.Null(ticketAssignedToIdDuringEmail);
        Assert.Equal(CancellationToken.None, capturedToken);
    }

    [Fact]
    public async Task UnassignTicket_InactivePreviousAssigneeAndInactiveRequesterWithValidEmails_StillReceiveEmails()
    {
        var dbName = $"UnassignInactiveUsers_{Guid.NewGuid():N}";
        var sentTo = new List<string>();
        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) => sentTo.AddRange(msg.To.Mailboxes.Select(m => m.Address)))
            .Returns(Task.CompletedTask);

        await using var sp = BuildInMemoryEmailProvider(dbName, smtpMock);

        Guid ticketId;
        await using (var scope = sp.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-inact@example.com", AppRoles.Admin, isActive: true);
            var (inactiveRequester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "inactive-req@example.com", AppRoles.Requester, isActive: false);
            var (inactiveAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "inactive-asg@example.com", AppRoles.Assignee, isActive: false);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(
                db,
                inactiveRequester.Id,
                subCategory.Id,
                status: TicketStatus.Resolved,
                assignedToId: inactiveAssignee.Id);
            ticketId = ticket.Id;

            var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
            var service = CreateAssignmentService(db, emailService);
            var result = await service.UnassignTicketAsync(ticketId, admin.Id, "Cleanup");

            Assert.True(result.Succeeded);
            Assert.Null(result.Data!.AssignedToId);
        }

        Assert.Equal(2, sentTo.Count);
        Assert.Contains("inactive-asg@example.com", sentTo);
        Assert.Contains("inactive-req@example.com", sentTo);
        Assert.DoesNotContain("admin-inact@example.com", sentTo);

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var logs = await verifyDb.EmailLogs.Where(l => l.TicketId == ticketId).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, l =>
        {
            Assert.Equal(EmailTypes.TicketUnassigned, l.EmailType);
            Assert.Equal(EmailStatus.Sent, l.Status);
        });
    }
}
