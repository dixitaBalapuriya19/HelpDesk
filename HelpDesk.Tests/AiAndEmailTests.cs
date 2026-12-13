using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models.Enums;
using Microsoft.AspNetCore.Identity;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Helpers;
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

public sealed class AiAndEmailTests
{
    [Fact]
    public void AiRedactionHelper_MasksPiiFinancialAndSecretPatterns()
    {
        var raw = "Employee alice@company.com PAN ABCDE1234F IFSC HDFC0001234 Salary: INR 85000 Bearer sk-1234567890abcdef";
        var redacted = AiRedactionHelper.Redact(raw);

        Assert.DoesNotContain("alice@company.com", redacted);
        Assert.DoesNotContain("ABCDE1234F", redacted);
        Assert.DoesNotContain("HDFC0001234", redacted);
        Assert.DoesNotContain("85000", redacted);
        Assert.DoesNotContain("sk-1234567890abcdef", redacted);
    }

    [Theory]
    [InlineData("Card 4111-1111-1111-1111", "4111-1111-1111-1111")]
    [InlineData("Card 4111 1111 1111 1111", "4111 1111 1111 1111")]
    [InlineData("Identifier 1234 5678 9012", "1234 5678 9012")]
    [InlineData("A/C 998877665544", "998877665544")]
    [InlineData("Account number: 112233445566", "112233445566")]
    [InlineData("IFSC SBIN0001234", "SBIN0001234")]
    [InlineData("Staff code EMP-12345", "EMP-12345")]
    [InlineData("Employee ID: E99881", "E99881")]
    [InlineData("Emp ID: 445566", "445566")]
    [InlineData("Staff ID: ST-7788", "ST-7788")]
    [InlineData("Call +91 98765 43210", "+91 98765 43210")]
    [InlineData("Mobile 98765 43210", "98765 43210")]
    [InlineData("PAN abcde1234f", "abcde1234f")]
    [InlineData("PAN ABCDE1234F", "ABCDE1234F")]
    public void AiRedactionHelper_MasksCardBankEmployeePhoneAndPanFormats(string input, string sensitiveValue)
    {
        var redacted = AiRedactionHelper.Redact(input);
        Assert.DoesNotContain(sensitiveValue, redacted, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AiRedactionHelper_MasksMultipleSensitiveValues_AndPreservesOrdinaryTextAndPerformance()
    {
        var raw =
            "Ticket #42 on 2026-12-12: Contact +91 98765 43210 or emp-12345, card 4111-1111-1111-1111, " +
            "A/C 1234 5678 9012, IFSC HDFC0001234, PAN abcde1234f for 3 days.";
        var redacted = AiRedactionHelper.Redact(raw);

        Assert.Contains("Ticket #42", redacted);
        Assert.Contains("2026-12-12", redacted);
        Assert.Contains("for 3 days", redacted);
        Assert.DoesNotContain("98765 43210", redacted);
        Assert.DoesNotContain("emp-12345", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("4111-1111-1111-1111", redacted);
        Assert.DoesNotContain("1234 5678 9012", redacted);
        Assert.DoesNotContain("HDFC0001234", redacted);
        Assert.DoesNotContain("abcde1234f", redacted, StringComparison.OrdinalIgnoreCase);

        // Long/malformed input remains bounded and fast
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var longInput = new string('a', 5000) + " salary: " + new string('9', 500) + " 4111-1111-1111-1111";
        var bounded = AiRedactionHelper.Redact(longInput, maxLength: 200);
        sw.Stop();
        Assert.True(bounded.Length <= 200);
        Assert.True(sw.ElapsedMilliseconds < 1000);
    }

    [Fact]
    public async Task AiTicketService_ProviderFailure_DoesNotThrowDuringTicketCreation()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);

        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Simulated provider outage"));

        var aiService = new AiTicketService(
            db,
            providerMock.Object,
            new Mock<INotificationService>().Object,
            Options.Create(new AiOptions { Enabled = true, ApiKey = "test-key", BaseUrl = "https://api.example.com/v1", Model = "test-model" }),
            NullLogger<AiTicketService>.Instance);

        await aiService.GeneratePriorityRecommendationForNewTicketAsync(ticket.Id);

        var persisted = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticket.Id);
        Assert.Equal(TicketPriority.Medium, persisted.Priority);
    }

    [Fact]
    public async Task EmailService_SmtpFailure_LogsSanitizedBoundedErrorWithoutCredentials()
    {
        var dbName = $"HelpDeskEmailTests_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options =>
            options.UseInMemoryDatabase(dbName)
                   .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        await using var sp = services.BuildServiceProvider();

        Guid requesterId;
        Guid ticketId;
        string ticketNumber;
        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "emp@example.com", AppRoles.Requester);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
            requesterId = requester.Id;
            ticketId = ticket.Id;
            ticketNumber = ticket.TicketNumber;
        }

        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP auth failed for smtp://user:secretpass@smtp.example.com:587"));

        var emailService = new EmailService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            smtpMock.Object,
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

        await emailService.SendTicketStatusChangedEmailAsync(
            ticketId,
            ticketNumber,
            TicketStatus.InProgress,
            [requesterId],
            excludedActorUserId: null);

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var logs = await verifyDb.EmailLogs.AsNoTracking().ToListAsync();
        Assert.Single(logs);
        Assert.Equal(EmailStatus.Failed, logs[0].Status);
        Assert.NotNull(logs[0].ErrorMessage);
        Assert.True(logs[0].ErrorMessage!.Length <= 500);
        Assert.DoesNotContain("secretpass", logs[0].ErrorMessage);
    }

    [Fact]
    public async Task SendTicketCreatedEmailAsync_SendsToRequesterAndAllActiveAdmins_WithTicketCreatedLogs()
    {
        var dbName = $"HelpDeskEmailTests_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options =>
            options.UseInMemoryDatabase(dbName)
                   .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        await using var sp = services.BuildServiceProvider();

        Guid requesterId;
        Guid ticketId;
        string ticketNumber;
        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
            await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin1@example.com", AppRoles.Admin);
            await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin2@example.com", AppRoles.Admin);
            await TestDbContextFactory.SeedUserWithRoleAsync(db, "inactive@example.com", AppRoles.Admin, isActive: false);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
            requesterId = requester.Id;
            ticketId = ticket.Id;
            ticketNumber = ticket.TicketNumber;
        }

        var sentMessages = new List<MimeMessage>();
        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) => sentMessages.Add(msg))
            .Returns(Task.CompletedTask);

        var emailService = CreateEmailService(sp, smtpMock.Object);

        await emailService.SendTicketCreatedEmailAsync(ticketId, ticketNumber, requesterId);

        Assert.Equal(3, sentMessages.Count);
        var recipients = sentMessages.SelectMany(m => m.To.Mailboxes.Select(x => x.Address)).ToList();
        Assert.Contains("req@example.com", recipients);
        Assert.Contains("admin1@example.com", recipients);
        Assert.Contains("admin2@example.com", recipients);
        Assert.DoesNotContain("inactive@example.com", recipients);

        foreach (var msg in sentMessages)
        {
            Assert.Equal($"HelpDesk Update: Ticket {ticketNumber} Created", msg.Subject);
            Assert.Contains(ticketNumber, msg.TextBody);
        }

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var logs = await verifyDb.EmailLogs.AsNoTracking().ToListAsync();
        Assert.Equal(3, logs.Count);
        Assert.All(logs, log =>
        {
            Assert.Equal(ticketId, log.TicketId);
            Assert.Equal(EmailTypes.TicketCreated, log.EmailType);
            Assert.Equal(EmailStatus.Sent, log.Status);
        });
    }

    [Fact]
    public async Task SendTicketCreatedEmailAsync_RequesterWithAdminRole_DoesNotSendDuplicateEmail()
    {
        var dbName = $"HelpDeskEmailTests_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options =>
            options.UseInMemoryDatabase(dbName)
                   .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        await using var sp = services.BuildServiceProvider();

        Guid dualUserId;
        Guid ticketId;
        string ticketNumber;
        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (dualUser, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "dual@example.com", AppRoles.Requester);
            var (_, adminRole) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "otheradmin@example.com", AppRoles.Admin);
            db.UserRoles.Add(new IdentityUserRole<Guid>
            {
                UserId = dualUser.Id,
                RoleId = adminRole.Id
            });
            await db.SaveChangesAsync();
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, dualUser.Id, subCategory.Id);
            dualUserId = dualUser.Id;
            ticketId = ticket.Id;
            ticketNumber = ticket.TicketNumber;
        }

        var sentRecipients = new List<string>();
        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((msg, _) =>
                sentRecipients.AddRange(msg.To.Mailboxes.Select(x => x.Address)))
            .Returns(Task.CompletedTask);

        var emailService = CreateEmailService(sp, smtpMock.Object);

        await emailService.SendTicketCreatedEmailAsync(ticketId, ticketNumber, dualUserId);

        Assert.Equal(2, sentRecipients.Count);
        Assert.Single(sentRecipients, r => r == "dual@example.com");
        Assert.Single(sentRecipients, r => r == "otheradmin@example.com");

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var logs = await verifyDb.EmailLogs.AsNoTracking().ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, log =>
        {
            Assert.Equal(EmailTypes.TicketCreated, log.EmailType);
            Assert.Equal(EmailStatus.Sent, log.Status);
        });
    }

    [Fact]
    public async Task TicketService_CreateTicketAsync_SmtpFailure_DoesNotInterruptTicketCreation()
    {
        var dbName = $"HelpDeskEmailTests_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<HelpDeskDbContext>(options =>
            options.UseInMemoryDatabase(dbName)
                   .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        await using var sp = services.BuildServiceProvider();

        Guid requesterId;
        Guid subCategoryId;
        await using (var seedScope = sp.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
            await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
            var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
            requesterId = requester.Id;
            subCategoryId = subCategory.Id;
        }

        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated SMTP outage"));

        var emailService = CreateEmailService(sp, smtpMock.Object);

        await using var testScope = sp.CreateAsyncScope();
        var testDb = testScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var notificationMock = new Mock<INotificationService>();
        var ticketService = new TicketService(
            testDb,
            notificationMock.Object,
            NullLogger<TicketService>.Instance,
            emailService);

        var result = await ticketService.CreateTicketAsync(
            new CreateTicketRequestDto
            {
                Title = "Test ticket creation resilience",
                Description = "Verifies SMTP failure does not break ticket creation.",
                SubCategoryId = subCategoryId
            },
            requesterId);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Data);

        await using var verifyScope = sp.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var logs = await verifyDb.EmailLogs.AsNoTracking().ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.Contains(logs, l => l.RecipientEmail == "req@example.com" && l.EmailType == EmailTypes.TicketCreated && l.Status == EmailStatus.Failed);
        Assert.Contains(logs, l => l.RecipientEmail == "admin@example.com" && l.EmailType == EmailTypes.TicketCreated && l.Status == EmailStatus.Failed);
    }

    [Fact]
    public async Task AiTicketService_InvalidPriorityOutput_DoesNotPersistRecommendationOrMutateTicket()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-invalid-prio@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);

        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiPriorityRecommendationOutput((TicketPriority)999, "Invalid enum value", "test-model"));

        var aiService = new AiTicketService(
            db,
            providerMock.Object,
            new Mock<INotificationService>().Object,
            Options.Create(new AiOptions { Enabled = true, ApiKey = "test-key", BaseUrl = "https://api.example.com/v1", Model = "test-model" }),
            NullLogger<AiTicketService>.Instance);

        await aiService.GeneratePriorityRecommendationForNewTicketAsync(ticket.Id);

        var persistedTicket = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticket.Id);
        Assert.Equal(TicketPriority.Medium, persistedTicket.Priority);
        Assert.Empty(await db.AIPriorityRecommendations.AsNoTracking().Where(r => r.TicketId == ticket.Id).ToListAsync());
    }

    [Fact]
    public async Task AiTicketService_SummaryProviderTimeoutOrMalformedOutput_PreservesFallbackAndDoesNotPersist()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-sum@example.com", AppRoles.Requester);
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-sum@example.com", AppRoles.Admin);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);

        var timeoutProvider = new Mock<IAiProvider>();
        timeoutProvider
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("Provider timed out"));

        var timeoutService = new AiTicketService(
            db,
            timeoutProvider.Object,
            new Mock<INotificationService>().Object,
            Options.Create(new AiOptions { Enabled = true, ApiKey = "test-key", BaseUrl = "https://api.example.com/v1", Model = "test-model" }),
            NullLogger<AiTicketService>.Instance);

        var timeoutResult = await timeoutService.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: true, admin.Id);
        Assert.False(timeoutResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.UnexpectedFailure, timeoutResult.ErrorKind);
        Assert.Empty(await db.TicketSummaries.AsNoTracking().Where(s => s.TicketId == ticket.Id).ToListAsync());

        var emptyProvider = new Mock<IAiProvider>();
        emptyProvider
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiTicketSummaryOutput("   ", "test-model"));

        var emptyService = new AiTicketService(
            db,
            emptyProvider.Object,
            new Mock<INotificationService>().Object,
            Options.Create(new AiOptions { Enabled = true, ApiKey = "test-key", BaseUrl = "https://api.example.com/v1", Model = "test-model" }),
            NullLogger<AiTicketService>.Instance);

        var emptyResult = await emptyService.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: true, admin.Id);
        Assert.False(emptyResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.UnexpectedFailure, emptyResult.ErrorKind);
        Assert.Empty(await db.TicketSummaries.AsNoTracking().Where(s => s.TicketId == ticket.Id).ToListAsync());
    }

    [Fact]
    public async Task AiTicketService_SummaryVisibility_EnforcesAdminOrAssignedAssigneeOnly()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-vis@example.com", AppRoles.Requester);
        var (assignedAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee1-vis@example.com", AppRoles.Assignee);
        var (otherAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "assignee2-vis@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);
        ticket.AssignedToId = assignedAssignee.Id;
        await db.SaveChangesAsync();

        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiTicketSummaryOutput("Concise ticket summary.", "test-model"));

        var aiService = new AiTicketService(
            db,
            providerMock.Object,
            new Mock<INotificationService>().Object,
            Options.Create(new AiOptions { Enabled = true, ApiKey = "test-key", BaseUrl = "https://api.example.com/v1", Model = "test-model" }),
            NullLogger<AiTicketService>.Instance);

        var requesterResult = await aiService.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: true, requester.Id);
        Assert.False(requesterResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, requesterResult.ErrorKind);

        var otherAssigneeResult = await aiService.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: true, otherAssignee.Id);
        Assert.False(otherAssigneeResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.NotFound, otherAssigneeResult.ErrorKind);

        var assignedResult = await aiService.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: true, assignedAssignee.Id);
        Assert.True(assignedResult.Succeeded);
        Assert.NotNull(assignedResult.Data);
        Assert.Equal("Concise ticket summary.", assignedResult.Data!.SummaryText);
    }

    private static EmailService CreateEmailService(IServiceProvider sp, ISmtpEmailSender smtpSender) =>
        new(
            sp.GetRequiredService<IServiceScopeFactory>(),
            smtpSender,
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
}
