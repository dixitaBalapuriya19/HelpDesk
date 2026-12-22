using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Users;
using HelpDesk.API.Models;
using HelpDesk.API.Services;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HelpDesk.Tests;

/// <summary>
/// Live SQL Server tests that prove rollback and concurrency guarantees. The EF Core in-memory provider
/// ignores transactions, so these tests are the only ones that can show a partial write being undone.
/// Each class instance gets its own temporary database, which is deleted afterwards.
/// </summary>
public sealed class SecurityCorrectionsSqlTests : IAsyncLifetime
{
    private const string StrongPassword = "Strong!Password123";
    private const string NewStrongPassword = "Another!Password456";
    private const string InvalidResetMessage = "This reset link is invalid or has expired. Request a new one.";

    private readonly string _connectionString =
        SqlTestConnection.Create($"HelpDesk_SecCorr_{Guid.NewGuid():N}");

    public async Task InitializeAsync()
    {
        await using var db = new HelpDeskDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<HelpDeskDbContext>()
                .UseSqlServer(_connectionString)
                .Options);
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = new HelpDeskDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<HelpDeskDbContext>()
                .UseSqlServer(_connectionString)
                .Options);
        await db.Database.EnsureDeletedAsync();
    }

    private ServiceProvider Services(SecurityCorrectionsTests.ToggleableUserValidator validator) =>
        SecurityCorrectionsTests.BuildIdentityServices(_connectionString, validator);

    private static async Task<Guid> SeedUserAsync(
        IServiceProvider sp,
        string email,
        bool mustChangePassword = false)
    {
        using var scope = sp.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await SecurityCorrectionsTests.CreateUserAsync(userManager, email, mustChangePassword);
        return user.Id;
    }

    private static async Task<ApplicationUser> LoadAsync(IServiceProvider sp, Guid userId)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        return await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId);
    }

    // ------------------------------------------------------------------
    // SEC-01 · profile update rollback
    // ------------------------------------------------------------------

    [Fact]
    public async Task UpdateUser_AuditPersistenceFailure_RollsBackTheProfileChange()
    {
        using var sp = Services(new SecurityCorrectionsTests.ToggleableUserValidator());
        var userId = await SeedUserAsync(sp, "audit-fail@example.com");

        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var service = SecurityCorrectionsTests.CreateUserManagementService(
                scope.ServiceProvider,
                new FaultInjectingAuditService(db, corruptEntry: true));

            await Assert.ThrowsAsync<DbUpdateException>(() =>
                service.UpdateUserAsync(userId, new UpdateUserRequestDto { FirstName = "Changed", LastName = "Name" }));
        }

        var stored = await LoadAsync(sp, userId);
        Assert.Equal("Original", stored.FirstName);
        using var verify = sp.CreateScope();
        Assert.Equal(0, await verify.ServiceProvider.GetRequiredService<HelpDeskDbContext>().AuditEntries.CountAsync());
    }

    [Fact]
    public async Task UpdateUser_CancellationWhileAuditIsRecorded_LeavesNoPartialChange()
    {
        using var sp = Services(new SecurityCorrectionsTests.ToggleableUserValidator());
        var userId = await SeedUserAsync(sp, "cancel-mid@example.com");
        using var cts = new CancellationTokenSource();

        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var service = SecurityCorrectionsTests.CreateUserManagementService(
                scope.ServiceProvider,
                new FaultInjectingAuditService(db, cancelOnRecord: cts));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.UpdateUserAsync(
                    userId,
                    new UpdateUserRequestDto { FirstName = "Cancelled", LastName = "Name" },
                    cts.Token));
        }

        var stored = await LoadAsync(sp, userId);
        Assert.Equal("Original", stored.FirstName);
    }

    // ------------------------------------------------------------------
    // SEC-02 · password reset and change rollback
    // ------------------------------------------------------------------

    [Fact]
    public async Task ResetPassword_UpdateFailureAfterPasswordWrite_RollsBackPasswordAndStamp()
    {
        var validator = new SecurityCorrectionsTests.ToggleableUserValidator();
        using var sp = Services(validator);
        var userId = await SeedUserAsync(sp, "reset-rollback@example.com", mustChangePassword: true);
        string token;
        string stampBefore;

        using (var scope = sp.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(userId.ToString());
            token = await userManager.GeneratePasswordResetTokenAsync(user!);
            stampBefore = user!.SecurityStamp!;
        }

        validator.FailUpdates = true;
        using (var scope = sp.CreateScope())
        {
            var auth = SecurityCorrectionsTests.CreateAuthService(scope.ServiceProvider);
            var result = await auth.ResetPasswordAsync("reset-rollback@example.com", token, NewStrongPassword);
            Assert.False(result.Succeeded);
        }

        using var check = sp.CreateScope();
        var checkManager = check.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var stored = await checkManager.FindByIdAsync(userId.ToString());
        Assert.True(await checkManager.CheckPasswordAsync(stored!, StrongPassword));
        Assert.False(await checkManager.CheckPasswordAsync(stored!, NewStrongPassword));
        Assert.True(stored!.MustChangePassword);
        Assert.Equal(stampBefore, stored.SecurityStamp);
    }

    [Fact]
    public async Task ChangePassword_UpdateFailureAfterPasswordWrite_RollsBackPasswordAndForcedChangeFlag()
    {
        var validator = new SecurityCorrectionsTests.ToggleableUserValidator();
        using var sp = Services(validator);
        var userId = await SeedUserAsync(sp, "change-rollback@example.com", mustChangePassword: true);
        validator.FailUpdates = true;

        using (var scope = sp.CreateScope())
        {
            var auth = SecurityCorrectionsTests.CreateAuthService(scope.ServiceProvider);
            var result = await auth.ChangePasswordAsync(userId, StrongPassword, NewStrongPassword);
            Assert.False(result.Succeeded);
        }

        using var check = sp.CreateScope();
        var checkManager = check.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var stored = await checkManager.FindByIdAsync(userId.ToString());
        Assert.True(await checkManager.CheckPasswordAsync(stored!, StrongPassword));
        Assert.False(await checkManager.CheckPasswordAsync(stored!, NewStrongPassword));
        Assert.True(stored!.MustChangePassword);
    }

    [Fact]
    public async Task ResetPassword_Success_ClearsALockoutThatIsStoredInTheDatabase()
    {
        using var sp = Services(new SecurityCorrectionsTests.ToggleableUserValidator());
        var userId = await SeedUserAsync(sp, "stored-lockout@example.com");

        string token;
        using (var scope = sp.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(userId.ToString());
            await userManager.SetLockoutEnabledAsync(user!, true);
            await userManager.SetLockoutEndDateAsync(user!, DateTimeOffset.UtcNow.AddMinutes(15));
            token = await userManager.GeneratePasswordResetTokenAsync(user!);
        }

        using (var scope = sp.CreateScope())
        {
            var auth = SecurityCorrectionsTests.CreateAuthService(scope.ServiceProvider);
            var result = await auth.ResetPasswordAsync("stored-lockout@example.com", token, NewStrongPassword);
            Assert.True(result.Succeeded, result.Error);
        }

        var stored = await LoadAsync(sp, userId);
        Assert.Null(stored.LockoutEnd);
        Assert.Equal(0, stored.AccessFailedCount);
    }

    // ------------------------------------------------------------------
    // SEC-06 · revoked-token cleanup
    // ------------------------------------------------------------------

    [Fact]
    public async Task Logout_RemovesExpiredRevocationsAndKeepsUnexpiredOnes()
    {
        using var sp = Services(new SecurityCorrectionsTests.ToggleableUserValidator());
        var userId = await SeedUserAsync(sp, "cleanup@example.com");
        var expiredId = Guid.NewGuid();
        var unexpiredId = Guid.NewGuid();
        var newSession = Guid.NewGuid();

        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.RevokedTokens.AddRange(
                new RevokedToken { TokenId = expiredId, UserId = userId, ExpiresAtUtc = now.AddHours(-1), RevokedAtUtc = now.AddHours(-2) },
                new RevokedToken { TokenId = unexpiredId, UserId = userId, ExpiresAtUtc = now.AddHours(1), RevokedAtUtc = now });
            await db.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var auth = SecurityCorrectionsTests.CreateAuthService(scope.ServiceProvider);
            Assert.True(await auth.LogoutAsync(userId, newSession, DateTimeOffset.UtcNow.AddMinutes(30)));
        }

        using var verify = sp.CreateScope();
        var verifyDb = verify.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        Assert.False(await verifyDb.RevokedTokens.AnyAsync(t => t.TokenId == expiredId));
        Assert.True(await verifyDb.RevokedTokens.AnyAsync(t => t.TokenId == unexpiredId));
        Assert.True(await verifyDb.RevokedTokens.AnyAsync(t => t.TokenId == newSession));
    }

    [Fact]
    public async Task Logout_ConcurrentRequestsForTheSameToken_BothSucceedAndOneRowRemains()
    {
        using var sp = Services(new SecurityCorrectionsTests.ToggleableUserValidator());
        var userId = await SeedUserAsync(sp, "concurrent-logout@example.com");
        var tokenId = Guid.NewGuid();
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(30);

        async Task<bool> LogoutOnceAsync()
        {
            using var scope = sp.CreateScope();
            var auth = SecurityCorrectionsTests.CreateAuthService(scope.ServiceProvider);
            return await auth.LogoutAsync(userId, tokenId, expiresAt);
        }

        var results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => LogoutOnceAsync()));

        Assert.All(results, r => Assert.True(r));
        using var verify = sp.CreateScope();
        var verifyDb = verify.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        Assert.Equal(1, await verifyDb.RevokedTokens.CountAsync(t => t.TokenId == tokenId));
    }
}

/// <summary>Writes an audit row that the database rejects, or cancels the request while the row is recorded.</summary>
internal sealed class FaultInjectingAuditService : HelpDesk.API.Services.Interfaces.IAuditService
{
    private readonly HelpDeskDbContext _db;
    private readonly bool _corruptEntry;
    private readonly CancellationTokenSource? _cancelOnRecord;

    public FaultInjectingAuditService(
        HelpDeskDbContext db,
        bool corruptEntry = false,
        CancellationTokenSource? cancelOnRecord = null)
    {
        _db = db;
        _corruptEntry = corruptEntry;
        _cancelOnRecord = cancelOnRecord;
    }

    public void Record(string area, string action, string targetId, string? targetLabel, string summary)
    {
        _db.AuditEntries.Add(new AuditEntry
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = DateTimeOffset.UtcNow,
            ActorEmail = "test@example.com",
            // A null Area violates the NOT NULL column, so SaveChanges fails at the database.
            Area = _corruptEntry ? null! : area,
            Action = action,
            TargetId = targetId,
            TargetLabel = targetLabel,
            Summary = summary
        });
        _cancelOnRecord?.Cancel();
    }
}
