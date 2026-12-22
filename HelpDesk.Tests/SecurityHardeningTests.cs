using System.Security.Claims;
using System.Text.Json;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Audit;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.DTOs.Categories;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace HelpDesk.Tests;

/// <summary>
/// Tests for the security fixes: password reset and change, forced password change,
/// per-session logout, the admin audit trail, and AI prompt redaction.
/// </summary>
public sealed class SecurityHardeningTests
{
    private const string StrongPassword = "Strong!Password123";
    private const string NewStrongPassword = "Another!Password456";
    private const string TestJwtKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";

    private static ServiceProvider BuildIdentityServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<HelpDeskDbContext>(o =>
            o.UseInMemoryDatabase($"SecurityHardening_{Guid.NewGuid():N}")
             .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<HelpDeskDbContext>()
            .AddDefaultTokenProviders();
        return services.BuildServiceProvider();
    }

    private static AuthService CreateAuthService(
        IServiceProvider sp,
        Mock<IPasswordResetMailer> mailer,
        out JwtTokenService tokenService,
        IAuditService? audit = null)
    {
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<HelpDeskDbContext>();

        var signInMock = new Mock<SignInManager<ApplicationUser>>(
            userManager,
            new HttpContextAccessor(),
            new Mock<IUserClaimsPrincipalFactory<ApplicationUser>>().Object,
            Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            new Microsoft.AspNetCore.Authentication.AuthenticationSchemeProvider(
                Options.Create(new Microsoft.AspNetCore.Authentication.AuthenticationOptions())),
            new DefaultUserConfirmation<ApplicationUser>());

        tokenService = new JwtTokenService(Options.Create(new JwtOptions
        {
            Issuer = "HelpDesk.API",
            Audience = "HelpDesk.Client",
            Key = TestJwtKey,
            AccessTokenMinutes = 30
        }));

        return new AuthService(
            userManager,
            signInMock.Object,
            tokenService,
            db,
            mailer.Object,
            NullLogger<AuthService>.Instance,
            audit);
    }

    private static async Task<ApplicationUser> CreateUserAsync(
        UserManager<ApplicationUser> userManager,
        string email,
        bool mustChangePassword = false)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FirstName = "Test",
            LastName = "User",
            IsActive = true,
            MustChangePassword = mustChangePassword,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var result = await userManager.CreateAsync(user, StrongPassword);
        Assert.True(result.Succeeded, string.Join(",", result.Errors.Select(e => e.Code)));
        return user;
    }

    [Fact]
    public async Task ForgotPassword_UnknownEmail_SendsNothingAndCompletesNormally()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var mailer = new Mock<IPasswordResetMailer>();
        var auth = CreateAuthService(scope.ServiceProvider, mailer, out _);

        await auth.ForgotPasswordAsync("nobody@example.com");

        mailer.Verify(m => m.SendResetLinkAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ForgotPassword_KnownEmail_SendsExactlyOneResetLinkWithAToken()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await CreateUserAsync(userManager, "reset-me@example.com");

        var mailer = new Mock<IPasswordResetMailer>();
        var auth = CreateAuthService(scope.ServiceProvider, mailer, out _);

        await auth.ForgotPasswordAsync("reset-me@example.com");

        mailer.Verify(m => m.SendResetLinkAsync(
                "reset-me@example.com",
                It.IsAny<string>(),
                It.Is<string>(t => !string.IsNullOrWhiteSpace(t)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ResetPassword_WithEmailedToken_SetsNewPassword_AndTokenCannotBeReused()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "single-use@example.com", mustChangePassword: true);
        var token = await userManager.GeneratePasswordResetTokenAsync(user);

        var auth = CreateAuthService(scope.ServiceProvider, new Mock<IPasswordResetMailer>(), out _);

        var first = await auth.ResetPasswordAsync("single-use@example.com", token, NewStrongPassword);
        Assert.True(first.Succeeded, first.Error);

        var reloaded = await userManager.FindByEmailAsync("single-use@example.com");
        Assert.True(await userManager.CheckPasswordAsync(reloaded!, NewStrongPassword));
        Assert.False(reloaded!.MustChangePassword);

        // The same token must not work a second time: the stamp changed when the password was reset.
        var second = await auth.ResetPasswordAsync("single-use@example.com", token, "Third!Password789");
        Assert.False(second.Succeeded);
        Assert.True(await userManager.CheckPasswordAsync(reloaded, NewStrongPassword));
    }

    [Fact]
    public async Task ResetPassword_TamperedOrWrongUserToken_IsRejectedWithGenericMessage()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await CreateUserAsync(userManager, "victim@example.com");
        var other = await CreateUserAsync(userManager, "other@example.com");
        var otherToken = await userManager.GeneratePasswordResetTokenAsync(other);

        var auth = CreateAuthService(scope.ServiceProvider, new Mock<IPasswordResetMailer>(), out _);

        // A token issued for another account must not reset this one.
        var result = await auth.ResetPasswordAsync("victim@example.com", otherToken, NewStrongPassword);

        Assert.False(result.Succeeded);
        Assert.Equal("This reset link is invalid or has expired. Request a new one.", result.Error);
        var victim = await userManager.FindByEmailAsync("victim@example.com");
        Assert.True(await userManager.CheckPasswordAsync(victim!, StrongPassword));
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_IsRejected()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "wrong-current@example.com", mustChangePassword: true);

        var auth = CreateAuthService(scope.ServiceProvider, new Mock<IPasswordResetMailer>(), out _);
        var result = await auth.ChangePasswordAsync(user.Id, "Not!TheRightOne1", NewStrongPassword);

        Assert.False(result.Succeeded);
        Assert.Equal("Your current password is incorrect.", result.Error);
        var reloaded = await userManager.FindByIdAsync(user.Id.ToString());
        Assert.True(reloaded!.MustChangePassword);
    }

    [Fact]
    public async Task ChangePassword_Success_ClearsFlag_RotatesStamp_AndIssuesWorkingToken()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "change-me@example.com", mustChangePassword: true);
        var originalStamp = user.SecurityStamp;

        var auth = CreateAuthService(scope.ServiceProvider, new Mock<IPasswordResetMailer>(), out _);
        var result = await auth.ChangePasswordAsync(user.Id, StrongPassword, NewStrongPassword);

        Assert.True(result.Succeeded, result.Error);
        Assert.NotNull(result.Auth);
        Assert.False(result.Auth!.User.MustChangePassword);

        var reloaded = await userManager.FindByIdAsync(user.Id.ToString());
        Assert.False(reloaded!.MustChangePassword);
        Assert.NotEqual(originalStamp, reloaded.SecurityStamp);
        Assert.True(await userManager.CheckPasswordAsync(reloaded, NewStrongPassword));
    }

    [Fact]
    public async Task ChangePassword_WritesPasswordChangedAudit_AndNeverThePasswordResetAction()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var user = await CreateUserAsync(userManager, "audit-change-pw@example.com");

        var audit = new AuditService(db, new HttpContextAccessor());
        var auth = CreateAuthService(scope.ServiceProvider, new Mock<IPasswordResetMailer>(), out _, audit);
        var result = await auth.ChangePasswordAsync(user.Id, StrongPassword, NewStrongPassword);
        Assert.True(result.Succeeded, result.Error);

        var entries = await db.AuditEntries.ToListAsync();
        var entry = Assert.Single(entries);
        Assert.Equal("Auth", entry.Area);
        Assert.Equal("PasswordChanged", entry.Action);
        Assert.Equal(user.Id.ToString(), entry.TargetId);
        Assert.DoesNotContain(NewStrongPassword, entry.Summary);
        Assert.DoesNotContain(StrongPassword, entry.Summary);
        Assert.DoesNotContain(entries, e => e.Action == "PasswordResetCompleted");
    }

    [Fact]
    public async Task ChangePassword_ToTheSamePassword_IsRejected()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "same-pass@example.com");

        var auth = CreateAuthService(scope.ServiceProvider, new Mock<IPasswordResetMailer>(), out _);
        var result = await auth.ChangePasswordAsync(user.Id, StrongPassword, StrongPassword);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Logout_RevokesOnlyTheGivenSession_AndLeavesOtherSessionsValid()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var user = await CreateUserAsync(userManager, "two-devices@example.com");

        var auth = CreateAuthService(scope.ServiceProvider, new Mock<IPasswordResetMailer>(), out var tokenService);
        var (laptopToken, _) = tokenService.GenerateAccessToken(user, [AppRoles.Requester]);
        var (phoneToken, _) = tokenService.GenerateAccessToken(user, [AppRoles.Requester]);

        var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
        var laptop = handler.ReadJwtToken(laptopToken);
        var phone = handler.ReadJwtToken(phoneToken);

        Assert.True(await auth.LogoutAsync(user.Id, Guid.Parse(laptop.Id), laptop.ValidTo));

        Assert.True(await db.RevokedTokens.AnyAsync(t => t.TokenId == Guid.Parse(laptop.Id)));
        Assert.False(await db.RevokedTokens.AnyAsync(t => t.TokenId == Guid.Parse(phone.Id)));

        // The security stamp is unchanged, so the phone's token is still valid for the user.
        var reloaded = await userManager.FindByIdAsync(user.Id.ToString());
        Assert.Equal(user.SecurityStamp, reloaded!.SecurityStamp);
    }

    [Fact]
    public async Task CreatingACategory_WritesAnAuditEntry_WithActorFromTheRequest()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "audit-admin@example.com", AppRoles.Admin);

        var httpContext = new DefaultHttpContext();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new Claim(ClaimTypes.Email, "audit-admin@example.com")
        ], "test"));
        httpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.7");
        var accessor = new HttpContextAccessor { HttpContext = httpContext };

        var categories = new CategoryService(
            db,
            new AuditService(db, accessor),
            NullLogger<CategoryService>.Instance);

        var result = await categories.CreateCategoryAsync(
            new CreateCategoryRequestDto { Name = "Audited Category", Description = "Created in a test." },
            admin.Id);

        Assert.True(result.Succeeded, result.ErrorKind.ToString());
        var entry = await db.AuditEntries.AsNoTracking().SingleAsync();
        Assert.Equal("Categories", entry.Area);
        Assert.Equal("Created", entry.Action);
        Assert.Equal(admin.Id, entry.ActorUserId);
        Assert.Equal("audit-admin@example.com", entry.ActorEmail);
        Assert.Equal("203.0.113.7", entry.IpAddress);
        Assert.DoesNotContain("password", entry.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AuditLogQuery_FiltersByAreaAndPages_NewestFirst()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var baseTime = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        db.AuditEntries.AddRange(
            new AuditEntry { Id = Guid.NewGuid(), OccurredAtUtc = baseTime, ActorEmail = "a@x.com", Area = "Users", Action = "Created", TargetId = "1", Summary = "one" },
            new AuditEntry { Id = Guid.NewGuid(), OccurredAtUtc = baseTime.AddHours(1), ActorEmail = "a@x.com", Area = "Users", Action = "Updated", TargetId = "1", Summary = "two" },
            new AuditEntry { Id = Guid.NewGuid(), OccurredAtUtc = baseTime.AddHours(2), ActorEmail = "a@x.com", Area = "Settings", Action = "Updated", TargetId = "s", Summary = "three" });
        await db.SaveChangesAsync();

        var query = new AuditLogQueryService(db);

        var users = await query.GetPageAsync(new AuditLogQueryDto { Area = "Users", PageSize = 1 });
        Assert.Equal(2, users.TotalCount);
        Assert.Single(users.Items);
        Assert.Equal("two", users.Items[0].Summary);

        var dayOnly = await query.GetPageAsync(new AuditLogQueryDto
        {
            FromDate = DateOnly.FromDateTime(baseTime.UtcDateTime),
            ToDate = DateOnly.FromDateTime(baseTime.UtcDateTime),
            PageSize = 10
        });
        Assert.Equal(3, dayOnly.TotalCount);

        var nextDay = await query.GetPageAsync(new AuditLogQueryDto
        {
            FromDate = DateOnly.FromDateTime(baseTime.UtcDateTime.AddDays(1)),
            PageSize = 10
        });
        Assert.Equal(0, nextDay.TotalCount);
    }

    [Fact]
    public async Task AiPriorityPrompt_NeverContainsRawSensitiveValues()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "prompt-req@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCategory.Id);

        ticket.Title = "Salary issue for alice.smith@company.com";
        ticket.Description = "Card 4111-1111-1111-1111, PAN ABCDE1234F, A/C 998877665544, salary INR 85000.";
        await db.SaveChangesAsync();

        AiPriorityRecommendationInput? captured = null;
        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
            .Callback<AiPriorityRecommendationInput, CancellationToken>((input, _) => captured = input)
            .ReturnsAsync(new AiPriorityRecommendationOutput(TicketPriority.Medium, "Routine.", "test-model"));

        var aiService = new AiTicketService(
            db,
            providerMock.Object,
            new Mock<INotificationService>().Object,
            Options.Create(new AiOptions { Enabled = true, ApiKey = "test-key", BaseUrl = "https://api.example.com/v1", Model = "test-model" }),
            NullLogger<AiTicketService>.Instance);

        await aiService.GeneratePriorityRecommendationForNewTicketAsync(ticket.Id);

        Assert.NotNull(captured);
        var outbound = JsonSerializer.Serialize(captured);
        Assert.DoesNotContain("alice.smith@company.com", outbound, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("4111-1111-1111-1111", outbound);
        Assert.DoesNotContain("ABCDE1234F", outbound, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("998877665544", outbound);
        Assert.DoesNotContain("85000", outbound);
    }

    [Fact]
    public async Task PasswordResetMailer_BuildsHtmlEmailWithAccountResetLinkAndNoSecretsInSubject()
    {
        MimeKit.MimeMessage? captured = null;
        var smtpMock = new Mock<ISmtpEmailSender>();
        smtpMock
            .Setup(s => s.SendAsync(It.IsAny<MimeKit.MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeKit.MimeMessage, CancellationToken>((msg, _) => captured = msg)
            .Returns(Task.CompletedTask);

        var mailer = new PasswordResetMailer(
            smtpMock.Object,
            Options.Create(new EmailOptions
            {
                Enabled = true,
                FromAddress = "noreply@helpdesk.local",
                FromName = "Help Desk"
            }),
            Options.Create(new PublicAppOptions { BaseUrl = "https://helpdesk.example.com/" }),
            NullLogger<PasswordResetMailer>.Instance);

        await mailer.SendResetLinkAsync("alex@example.com", "Alex Morgan", "tok+1/2=3");

        Assert.NotNull(captured);
        Assert.Equal("Help Desk \u2013 Password Reset Request", captured!.Subject);
        Assert.NotNull(captured.HtmlBody);
        Assert.NotNull(captured.TextBody);
        Assert.Contains("https://helpdesk.example.com/account/reset-password?email=alex%40example.com&amp;token=tok%2B1%2F2%3D3", captured.HtmlBody);
        Assert.Contains("https://helpdesk.example.com/account/reset-password?email=alex%40example.com&token=tok%2B1%2F2%3D3", captured.TextBody);
        Assert.Contains("30 minutes", captured.HtmlBody);
        Assert.Contains("Help Desk", captured.HtmlBody);
    }

    [Fact]
    public async Task PasswordReset_AuditsRequestAndCompletionWithoutSecrets_RotatesStamp_AndClearsLockout()
    {
        using var sp = BuildIdentityServices();
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var user = await CreateUserAsync(userManager, "audit-reset@example.com", mustChangePassword: true);
        var originalStamp = user.SecurityStamp;

        await userManager.AccessFailedAsync(user);
        await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(15));

        string? capturedToken = null;
        var mailer = new Mock<IPasswordResetMailer>();
        mailer
            .Setup(m => m.SendResetLinkAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((_, _, tok, _) => capturedToken = tok)
            .Returns(Task.CompletedTask);

        var audit = new AuditService(db, new HttpContextAccessor());
        var signInMock = new Mock<SignInManager<ApplicationUser>>(
            userManager,
            new HttpContextAccessor(),
            new Mock<IUserClaimsPrincipalFactory<ApplicationUser>>().Object,
            Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            new Microsoft.AspNetCore.Authentication.AuthenticationSchemeProvider(
                Options.Create(new Microsoft.AspNetCore.Authentication.AuthenticationOptions())),
            new DefaultUserConfirmation<ApplicationUser>());

        var tokenService = new JwtTokenService(Options.Create(new JwtOptions
        {
            Issuer = "HelpDesk.API",
            Audience = "HelpDesk.Client",
            Key = TestJwtKey,
            AccessTokenMinutes = 30
        }));

        var auth = new AuthService(
            userManager,
            signInMock.Object,
            tokenService,
            db,
            mailer.Object,
            NullLogger<AuthService>.Instance,
            audit);

        await auth.ForgotPasswordAsync("audit-reset@example.com");
        Assert.False(string.IsNullOrWhiteSpace(capturedToken));

        var weakResult = await auth.ResetPasswordAsync("audit-reset@example.com", capturedToken!, "weak");
        Assert.False(weakResult.Succeeded);

        var resetResult = await auth.ResetPasswordAsync("audit-reset@example.com", capturedToken!, NewStrongPassword);
        Assert.True(resetResult.Succeeded, resetResult.Error);

        var reloaded = await userManager.FindByEmailAsync("audit-reset@example.com");
        Assert.NotNull(reloaded);
        Assert.NotEqual(originalStamp, reloaded!.SecurityStamp);
        Assert.False(reloaded.MustChangePassword);
        Assert.Equal(0, reloaded.AccessFailedCount);
        Assert.Null(reloaded.LockoutEnd);

        var entries = await db.AuditEntries.OrderBy(a => a.OccurredAtUtc).ToListAsync();
        Assert.Contains(entries, e => e.Area == "Auth" && e.Action == "PasswordResetRequested");
        Assert.Contains(entries, e => e.Area == "Auth" && e.Action == "PasswordResetCompleted");
        // A reset is not a change: the reset path must never write the change-password action.
        Assert.DoesNotContain(entries, e => e.Action == "PasswordChanged");
        foreach (var entry in entries)
        {
            Assert.DoesNotContain(capturedToken!, entry.Summary);
            Assert.DoesNotContain(NewStrongPassword, entry.Summary);
        }
    }
}
