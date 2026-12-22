using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Users;
using HelpDesk.API.Models;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Authentication;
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
/// Regression tests for the post-audit corrections: atomic profile updates (SEC-01), reliable password
/// reset and change (SEC-02) and safe revoked-token cleanup (SEC-06).
///
/// In-memory tests check behaviour. Tests that claim a rollback run against live SQL Server, because the
/// EF Core in-memory provider ignores transactions and cannot prove that a rollback happened.
/// </summary>
public sealed class SecurityCorrectionsTests
{
    private const string StrongPassword = "Strong!Password123";
    private const string NewStrongPassword = "Another!Password456";
    private const string InvalidResetMessage = "This reset link is invalid or has expired. Request a new one.";
    private const string TestJwtKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";

    /// <summary>
    /// Identity runs validators inside UserManager.UpdateAsync. Tests switch failures on after seeding, so the
    /// failure hits the application's own update rather than user creation.
    /// </summary>
    internal sealed class ToggleableUserValidator : IUserValidator<ApplicationUser>
    {
        public bool FailUpdates { get; set; }
        public string FailureCode { get; set; } = "TestInjectedFailure";

        public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user) =>
            Task.FromResult(FailUpdates
                ? IdentityResult.Failed(new IdentityError { Code = FailureCode, Description = "Injected failure." })
                : IdentityResult.Success);
    }

    internal static ServiceProvider BuildIdentityServices(string? sqlConnectionString, ToggleableUserValidator validator)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddHttpContextAccessor();

        if (sqlConnectionString is null)
        {
            services.AddDbContext<HelpDeskDbContext>(o =>
                o.UseInMemoryDatabase($"SecurityCorrections_{Guid.NewGuid():N}")
                 .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        }
        else
        {
            services.AddDbContext<HelpDeskDbContext>(o => o.UseSqlServer(sqlConnectionString));
        }

        // Registered before AddIdentityCore so this is the only user validator, which keeps test outcomes deterministic.
        services.AddSingleton<IUserValidator<ApplicationUser>>(validator);
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<HelpDeskDbContext>()
            .AddDefaultTokenProviders();
        return services.BuildServiceProvider();
    }

    internal static AuthService CreateAuthService(IServiceProvider sp, Mock<IPasswordResetMailer>? mailer = null)
    {
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<HelpDeskDbContext>();

        var signInMock = new Mock<SignInManager<ApplicationUser>>(
            userManager,
            new HttpContextAccessor(),
            new Mock<IUserClaimsPrincipalFactory<ApplicationUser>>().Object,
            Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            new AuthenticationSchemeProvider(Options.Create(new AuthenticationOptions())),
            new DefaultUserConfirmation<ApplicationUser>());

        var tokenService = new JwtTokenService(Options.Create(new JwtOptions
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
            (mailer ?? new Mock<IPasswordResetMailer>()).Object,
            NullLogger<AuthService>.Instance);
    }

    internal static UserManagementService CreateUserManagementService(
        IServiceProvider sp,
        IAuditService auditService)
    {
        var db = sp.GetRequiredService<HelpDeskDbContext>();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        return new UserManagementService(
            db,
            userManager,
            new NotificationService(db, NullLogger<NotificationService>.Instance),
            new Mock<IEmailService>().Object,
            auditService,
            NullLogger<UserManagementService>.Instance);
    }

    internal static async Task<ApplicationUser> CreateUserAsync(
        UserManager<ApplicationUser> userManager,
        string email,
        bool mustChangePassword = false,
        string lastName = "User")
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FirstName = "Original",
            LastName = lastName,
            IsActive = true,
            MustChangePassword = mustChangePassword,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var result = await userManager.CreateAsync(user, StrongPassword);
        Assert.True(result.Succeeded, string.Join(",", result.Errors.Select(e => e.Code)));
        return user;
    }

    // ------------------------------------------------------------------
    // SEC-01 · UpdateUserAsync (in-memory behaviour)
    // ------------------------------------------------------------------

    [Fact]
    public async Task UpdateUser_Success_CreatesExactlyOneAuditEntry()
    {
        using var sp = BuildIdentityServices(null, new ToggleableUserValidator());
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "profile-ok@example.com");

        var service = CreateUserManagementService(
            scope.ServiceProvider,
            new AuditService(db, new HttpContextAccessor()));

        var result = await service.UpdateUserAsync(user.Id, new UpdateUserRequestDto { FirstName = "Renamed", LastName = "Person" });

        Assert.True(result.Succeeded);
        Assert.Equal(1, await db.AuditEntries.CountAsync(a => a.Area == "Users" && a.Action == "Updated" && a.TargetId == user.Id.ToString()));
    }

    [Fact]
    public async Task UpdateUser_IdentityFailure_CreatesNoAuditEntry()
    {
        var validator = new ToggleableUserValidator();
        using var sp = BuildIdentityServices(null, validator);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "profile-fail@example.com");

        validator.FailUpdates = true;
        var service = CreateUserManagementService(scope.ServiceProvider, new AuditService(db, new HttpContextAccessor()));

        var result = await service.UpdateUserAsync(user.Id, new UpdateUserRequestDto { FirstName = "Rejected", LastName = "Person" });

        Assert.False(result.Succeeded);
        Assert.Equal(0, await db.AuditEntries.CountAsync());
    }

    // ------------------------------------------------------------------
    // SEC-02 · ResetPasswordAsync and ChangePasswordAsync (in-memory behaviour)
    // ------------------------------------------------------------------

    [Fact]
    public async Task ResetPassword_Success_ClearsLockoutEndAndFailedAttempts()
    {
        using var sp = BuildIdentityServices(null, new ToggleableUserValidator());
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "locked@example.com", mustChangePassword: true);

        Assert.True((await userManager.SetLockoutEnabledAsync(user, true)).Succeeded);
        for (var i = 0; i < 5; i++)
        {
            await userManager.AccessFailedAsync(user);
        }
        Assert.True(await userManager.IsLockedOutAsync(user));

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var auth = CreateAuthService(scope.ServiceProvider);

        var result = await auth.ResetPasswordAsync(user.Email!, token, NewStrongPassword);

        Assert.True(result.Succeeded, result.Error);
        var reloaded = await userManager.FindByIdAsync(user.Id.ToString());
        Assert.NotNull(reloaded);
        Assert.Null(reloaded!.LockoutEnd);
        Assert.Equal(0, await userManager.GetAccessFailedCountAsync(reloaded));
        Assert.False(await userManager.IsLockedOutAsync(reloaded));
        Assert.False(reloaded.MustChangePassword);
        Assert.True(await userManager.CheckPasswordAsync(reloaded, NewStrongPassword));
    }

    [Fact]
    public async Task ResetPassword_SubsequentIdentityFailure_DoesNotReportSuccess()
    {
        var validator = new ToggleableUserValidator();
        using var sp = BuildIdentityServices(null, validator);
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "update-fails@example.com");
        var token = await userManager.GeneratePasswordResetTokenAsync(user);

        validator.FailUpdates = true;
        var auth = CreateAuthService(scope.ServiceProvider);

        var result = await auth.ResetPasswordAsync(user.Email!, token, NewStrongPassword);

        Assert.False(result.Succeeded);
        Assert.NotEqual(InvalidResetMessage, result.Error);
        Assert.DoesNotContain("Injected failure", result.Error);
    }

    [Fact]
    public async Task ResetPassword_ConcurrencyFailure_ReturnsGenericResetMessageWithoutRawIdentityText()
    {
        var validator = new ToggleableUserValidator { FailUpdates = false, FailureCode = "ConcurrencyFailure" };
        using var sp = BuildIdentityServices(null, validator);
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "race@example.com");
        var token = await userManager.GeneratePasswordResetTokenAsync(user);

        validator.FailUpdates = true;
        var auth = CreateAuthService(scope.ServiceProvider);

        var result = await auth.ResetPasswordAsync(user.Email!, token, NewStrongPassword);

        Assert.False(result.Succeeded);
        Assert.Equal(InvalidResetMessage, result.Error);
    }

    [Fact]
    public async Task ResetPassword_TokenReplay_ReturnsGenericResetMessage()
    {
        using var sp = BuildIdentityServices(null, new ToggleableUserValidator());
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "replay@example.com");
        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var auth = CreateAuthService(scope.ServiceProvider);

        var first = await auth.ResetPasswordAsync(user.Email!, token, NewStrongPassword);
        var replay = await auth.ResetPasswordAsync(user.Email!, token, "Third!Password789");

        Assert.True(first.Succeeded);
        Assert.False(replay.Succeeded);
        Assert.Equal(InvalidResetMessage, replay.Error);
    }

    [Fact]
    public async Task ChangePassword_InvalidatesOtherSessionsBySecurityStampRotation()
    {
        using var sp = BuildIdentityServices(null, new ToggleableUserValidator());
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "sessions@example.com");
        var stampBefore = (await userManager.FindByIdAsync(user.Id.ToString()))!.SecurityStamp;
        var auth = CreateAuthService(scope.ServiceProvider);

        var result = await auth.ChangePasswordAsync(user.Id, StrongPassword, NewStrongPassword);

        Assert.True(result.Succeeded, result.Error);
        var stampAfter = (await userManager.FindByIdAsync(user.Id.ToString()))!.SecurityStamp;
        Assert.NotEqual(stampBefore, stampAfter);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_PreservesMustChangePasswordFlag()
    {
        using var sp = BuildIdentityServices(null, new ToggleableUserValidator());
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "forced@example.com", mustChangePassword: true);
        var auth = CreateAuthService(scope.ServiceProvider);

        var result = await auth.ChangePasswordAsync(user.Id, "Wrong!Password000", NewStrongPassword);

        Assert.False(result.Succeeded);
        var reloaded = await userManager.FindByIdAsync(user.Id.ToString());
        Assert.True(reloaded!.MustChangePassword);
        Assert.True(await userManager.CheckPasswordAsync(reloaded, StrongPassword));
    }

    // ------------------------------------------------------------------
    // SEC-06 · LogoutAsync revocation cleanup (in-memory behaviour)
    // ------------------------------------------------------------------

    [Fact]
    public async Task Logout_RevokesOnlyTheCurrentSession()
    {
        using var sp = BuildIdentityServices(null, new ToggleableUserValidator());
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await CreateUserAsync(userManager, "logout-one@example.com");
        var auth = CreateAuthService(scope.ServiceProvider);

        var currentSession = Guid.NewGuid();
        var otherSession = Guid.NewGuid();

        Assert.True(await auth.LogoutAsync(user.Id, currentSession, DateTimeOffset.UtcNow.AddMinutes(30)));

        Assert.True(await db.RevokedTokens.AnyAsync(t => t.TokenId == currentSession));
        Assert.False(await db.RevokedTokens.AnyAsync(t => t.TokenId == otherSession));
    }
}
