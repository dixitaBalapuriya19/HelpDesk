using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.API.Validators;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using Moq;

namespace HelpDesk.Tests;

/// <summary>
/// Covers Admin ticket creation: self-service (Mode A) and creation on behalf of an active employee (Mode B),
/// including authorization, requester/creator attribution, notifications and email recipients.
/// </summary>
public sealed class AdminTicketCreationTests
{
    private sealed record Fixture(
        HelpDeskDbContext Db,
        ApplicationUser Admin,
        ApplicationUser Employee,
        ApplicationUser OtherRequester,
        ApplicationUser InactiveEmployee,
        ApplicationUser Assignee,
        ApplicationUser InactiveAdmin,
        Guid SubCategoryId);

    private static async Task<Fixture> SeedAsync()
    {
        var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (employee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "employee@example.com", AppRoles.Requester);
        var (otherRequester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "other@example.com", AppRoles.Requester);
        var (inactiveEmployee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "inactive@example.com", AppRoles.Requester, isActive: false);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee@example.com", AppRoles.Assignee);
        var (inactiveAdmin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "inactive-admin@example.com", AppRoles.Admin, isActive: false);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);

        return new Fixture(db, admin, employee, otherRequester, inactiveEmployee, assignee, inactiveAdmin, subCategory.Id);
    }

    private static CreateTicketRequestDto Request(Guid subCategoryId, Guid? requesterUserId = null) => new()
    {
        Title = "VPN access is not working",
        Description = "Cannot connect to the corporate VPN since this morning.",
        SubCategoryId = subCategoryId,
        RequesterUserId = requesterUserId
    };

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
            .ReturnsAsync(new List<Notification>());
        return mock;
    }

    private static TicketService CreateService(HelpDeskDbContext db, INotificationService notifications, IEmailService? email = null) =>
        new(db, notifications, NullLogger<TicketService>.Instance, email);

    // ---------- Mode A: Admin creates a ticket for themselves ----------

    [Fact]
    public async Task AdminSelfCreate_RecordsAdminAsRequesterAndCreator()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId), f.Admin.Id);

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(f.Admin.Id, result.Data!.RequesterId);

        var ticket = await f.Db.Tickets.AsNoTracking().SingleAsync();
        Assert.Equal(f.Admin.Id, ticket.RequesterId);

        var history = await f.Db.TicketStatusHistories.AsNoTracking().SingleAsync();
        Assert.Equal(f.Admin.Id, history.ChangedByUserId);
        Assert.Equal(TicketStatus.New, history.NewStatus);
    }

    // ---------- Mode B: Admin creates a ticket on behalf of an employee ----------

    [Fact]
    public async Task AdminOnBehalf_ActiveEmployee_EmployeeIsRequesterAndAdminIsRecordedCreator()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.Employee.Id), f.Admin.Id);

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(f.Employee.Id, result.Data!.RequesterId);
        Assert.Equal("Test Requester", result.Data.RequesterName);

        var ticket = await f.Db.Tickets.AsNoTracking().SingleAsync();
        Assert.Equal(f.Employee.Id, ticket.RequesterId);

        var history = await f.Db.TicketStatusHistories.AsNoTracking().SingleAsync();
        Assert.Equal(f.Admin.Id, history.ChangedByUserId);
    }

    [Fact]
    public async Task AdminOnBehalf_CreatesExactlyOneTicketAndOneHistoryRow()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.Employee.Id), f.Admin.Id);

        Assert.True(result.Succeeded);
        Assert.Equal(1, await f.Db.Tickets.CountAsync());
        Assert.Equal(1, await f.Db.TicketStatusHistories.CountAsync());
    }

    [Fact]
    public async Task AdminOnBehalf_NotifiesEmployeeAndExcludesAdminCreator()
    {
        var f = await SeedAsync();
        var notifications = CreateNotificationMock();
        var service = CreateService(f.Db, notifications.Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.Employee.Id), f.Admin.Id);

        Assert.True(result.Succeeded);
        notifications.Verify(n => n.StageTicketNotificationsAsync(
                result.Data!.Id,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(f.Employee.Id)),
                true,
                f.Admin.Id,
                It.IsAny<string>(),
                It.IsAny<string>(),
                NotificationTypes.TicketCreated,
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AdminOnBehalf_SendsTicketCreatedEmailOnceWithEmployeeAndCreator()
    {
        var f = await SeedAsync();
        var email = new Mock<IEmailService>();
        email.Setup(e => e.SendTicketCreatedEmailAsync(
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<Guid?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<Guid?>()))
            .Returns(Task.CompletedTask);

        var service = CreateService(f.Db, CreateNotificationMock().Object, email.Object);
        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.Employee.Id), f.Admin.Id);

        Assert.True(result.Succeeded);
        email.Verify(e => e.SendTicketCreatedEmailAsync(
                result.Data!.Id,
                result.Data.TicketNumber,
                f.Employee.Id,
                It.IsAny<CancellationToken>(),
                f.Admin.Id),
            Times.Once);
    }

    [Fact]
    public async Task AdminOnBehalf_RealEmailService_EmployeeGetsEmail_CreatorAdminDoesNot_OtherAdminDoes()
    {
        var dbName = $"HelpDeskAdminCreate_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options =>
            options.UseInMemoryDatabase(dbName)
                   .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        await using var sp = services.BuildServiceProvider();

        Guid adminId;
        Guid employeeId;
        Guid subCategoryId;
        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "creator-admin@example.com", AppRoles.Admin);
            await TestDbContextFactory.SeedUserWithRoleAsync(db, "other-admin@example.com", AppRoles.Admin);
            var (employee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "emp@example.com", AppRoles.Requester);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            adminId = admin.Id;
            employeeId = employee.Id;
            subCategoryId = subCategory.Id;
        }

        var sent = new List<MimeMessage>();
        var smtp = new Mock<ISmtpEmailSender>();
        smtp.Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) => sent.Add(msg))
            .Returns(Task.CompletedTask);

        var emailService = new EmailService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            smtp.Object,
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

        await using var testScope = sp.CreateAsyncScope();
        var testDb = testScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var service = CreateService(testDb, CreateNotificationMock().Object, emailService);

        var result = await service.CreateTicketAsync(Request(subCategoryId, employeeId), adminId);
        Assert.True(result.Succeeded, result.ErrorMessage);

        var recipients = sent.SelectMany(m => m.To.Mailboxes.Select(x => x.Address)).ToList();
        Assert.Contains("emp@example.com", recipients);
        Assert.Contains("other-admin@example.com", recipients);
        Assert.DoesNotContain("creator-admin@example.com", recipients);
        Assert.Equal(2, recipients.Count);
        Assert.Equal(2, recipients.Distinct().Count());
    }

    // ---------- Rejections ----------

    [Fact]
    public async Task AdminOnBehalf_InactiveEmployee_IsRejected_AndNoTicketCreated()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.InactiveEmployee.Id), f.Admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, result.ErrorKind);
        Assert.Equal(0, await f.Db.Tickets.CountAsync());
        Assert.Equal(0, await f.Db.TicketStatusHistories.CountAsync());
    }

    [Fact]
    public async Task AdminOnBehalf_NonexistentEmployee_IsRejected_AndNoTicketCreated()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, Guid.NewGuid()), f.Admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, result.ErrorKind);
        Assert.Equal(0, await f.Db.Tickets.CountAsync());
    }

    [Fact]
    public async Task AdminOnBehalf_UserWithoutRequesterRole_IsRejected()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.Assignee.Id), f.Admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, result.ErrorKind);
        Assert.Equal(0, await f.Db.Tickets.CountAsync());
    }

    [Fact]
    public async Task AdminOnBehalf_InactiveAdminCreator_IsForbidden()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.Employee.Id), f.InactiveAdmin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
        Assert.Equal(0, await f.Db.Tickets.CountAsync());
    }

    [Fact]
    public async Task NonAdminRequester_CannotCreateOnBehalfOfAnotherEmployee()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.OtherRequester.Id), f.Employee.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
        Assert.Equal(0, await f.Db.Tickets.CountAsync());
    }

    [Fact]
    public async Task Assignee_CannotCreateOnBehalfOfAnotherEmployee()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId, f.Employee.Id), f.Assignee.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
        Assert.Equal(0, await f.Db.Tickets.CountAsync());
    }

    [Fact]
    public async Task Assignee_CannotCreateTicketForThemselves()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId), f.Assignee.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, result.ErrorKind);
    }

    [Fact]
    public async Task AdminOnBehalf_InvalidSubCategory_IsRejectedWithoutCreatingTicket()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var result = await service.CreateTicketAsync(Request(Guid.NewGuid(), f.Employee.Id), f.Admin.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, result.ErrorKind);
        Assert.Equal(0, await f.Db.Tickets.CountAsync());
    }

    [Fact]
    public void Validator_RejectsEmptyRequesterUserId_WhenProvided()
    {
        var validator = new CreateTicketRequestValidator();
        var result = validator.Validate(Request(Guid.NewGuid(), Guid.Empty));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateTicketRequestDto.RequesterUserId));
    }

    [Fact]
    public void Validator_AcceptsMissingRequesterUserId()
    {
        var validator = new CreateTicketRequestValidator();
        var result = validator.Validate(Request(Guid.NewGuid()));

        Assert.True(result.IsValid);
    }

    // ---------- Regression: Requester self-service is unchanged ----------

    [Fact]
    public async Task Requester_SelfCreate_IsUnchanged_RequesterIsRequesterAndCreator()
    {
        var f = await SeedAsync();
        var notifications = CreateNotificationMock();
        var service = CreateService(f.Db, notifications.Object);

        var result = await service.CreateTicketAsync(Request(f.SubCategoryId), f.Employee.Id);

        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.Equal(f.Employee.Id, result.Data!.RequesterId);

        var history = await f.Db.TicketStatusHistories.AsNoTracking().SingleAsync();
        Assert.Equal(f.Employee.Id, history.ChangedByUserId);

        // Self-service keeps the original notification shape: no extra candidates, actor excluded.
        notifications.Verify(n => n.StageTicketNotificationsAsync(
                result.Data.Id,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 0),
                true,
                f.Employee.Id,
                It.IsAny<string>(),
                It.IsAny<string>(),
                NotificationTypes.TicketCreated,
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task OnBehalfTicket_IsVisibleToEmployeeAndAdmin()
    {
        var f = await SeedAsync();
        var service = CreateService(f.Db, CreateNotificationMock().Object);

        var created = await service.CreateTicketAsync(Request(f.SubCategoryId, f.Employee.Id), f.Admin.Id);
        Assert.True(created.Succeeded);

        var employeeView = await service.GetTicketByIdAsync(created.Data!.Id, f.Employee.Id);
        var adminView = await service.GetTicketByIdAsync(created.Data.Id, f.Admin.Id);

        Assert.True(employeeView.Succeeded);
        Assert.True(adminView.Succeeded);
        Assert.Equal(f.Employee.Id, employeeView.Data!.RequesterId);
    }
}
