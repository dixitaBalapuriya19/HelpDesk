using HelpDesk.API.Constants;
using HelpDesk.API.Models;
using HelpDesk.API.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Data;

/// <summary>
/// Idempotently seeds required application roles and the initial bootstrap Admin account on startup.
/// </summary>
public sealed class IdentitySeeder
{
    private static readonly string[] RequiredRoles =
    [
        AppRoles.Requester,
        AppRoles.Assignee,
        AppRoles.Admin
    ];

    private readonly HelpDeskDbContext _dbContext;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly BootstrapAdminOptions _bootstrapOptions;
    private readonly ILogger<IdentitySeeder> _logger;

    public IdentitySeeder(
        HelpDeskDbContext dbContext,
        RoleManager<IdentityRole<Guid>> roleManager,
        UserManager<ApplicationUser> userManager,
        IOptions<BootstrapAdminOptions> bootstrapOptions,
        ILogger<IdentitySeeder> logger)
    {
        _dbContext = dbContext;
        _roleManager = roleManager;
        _userManager = userManager;
        _bootstrapOptions = bootstrapOptions.Value;
        _logger = logger;
    }

    /// <summary>
    /// Ensures required roles exist and provisions the initial Admin user when configured.
    /// </summary>
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await SeedRolesAsync();
        await SeedBootstrapAdminAsync(cancellationToken);
    }

    private async Task SeedRolesAsync()
    {
        foreach (var roleName in RequiredRoles)
        {
            if (await _roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var role = new IdentityRole<Guid>(roleName)
            {
                Id = Guid.NewGuid()
            };

            var createRoleResult = await _roleManager.CreateAsync(role);
            if (!createRoleResult.Succeeded)
            {
                var errors = FormatIdentityErrors(createRoleResult);
                throw new InvalidOperationException(
                    $"Failed to create required role '{roleName}': {errors}");
            }

            _logger.LogInformation("Seeded application role '{RoleName}'.", roleName);
        }
    }

    private async Task SeedBootstrapAdminAsync(CancellationToken cancellationToken)
    {
        var email = _bootstrapOptions.Email?.Trim();
        var firstName = _bootstrapOptions.FirstName?.Trim();
        var lastName = _bootstrapOptions.LastName?.Trim();
        var password = _bootstrapOptions.Password;

        var hasAnyValue =
            !string.IsNullOrWhiteSpace(email) ||
            !string.IsNullOrWhiteSpace(password) ||
            !string.IsNullOrWhiteSpace(firstName) ||
            !string.IsNullOrWhiteSpace(lastName);

        if (!hasAnyValue)
        {
            _logger.LogInformation(
                "BootstrapAdmin configuration is absent; skipping initial Admin account provisioning.");
            return;
        }

        var missingKeys = new List<string>();
        if (string.IsNullOrWhiteSpace(email)) missingKeys.Add("BootstrapAdmin:Email");
        if (string.IsNullOrWhiteSpace(password)) missingKeys.Add("BootstrapAdmin:Password");
        if (string.IsNullOrWhiteSpace(firstName)) missingKeys.Add("BootstrapAdmin:FirstName");
        if (string.IsNullOrWhiteSpace(lastName)) missingKeys.Add("BootstrapAdmin:LastName");

        if (missingKeys.Count > 0)
        {
            throw new InvalidOperationException(
                $"Incomplete BootstrapAdmin configuration. Missing required values: {string.Join(", ", missingKeys)}.");
        }

        var existingUser = await _userManager.FindByEmailAsync(email!);
        if (existingUser is not null)
        {
            var hasAdminRole = await _userManager.IsInRoleAsync(existingUser, AppRoles.Admin);
            if (!hasAdminRole)
            {
                _logger.LogError(
                    "Bootstrap admin account already exists for configured email '{Email}' without the '{RoleName}' role.",
                    email,
                    AppRoles.Admin);

                throw new InvalidOperationException(
                    $"Account '{email}' already exists without the '{AppRoles.Admin}' role. Refusing to silently grant elevated privileges.");
            }

            _logger.LogInformation(
                "Bootstrap admin account '{Email}' already exists with '{RoleName}' role; leaving account unchanged.",
                email,
                AppRoles.Admin);
            return;
        }

        var existingAdmins = await _userManager.GetUsersInRoleAsync(AppRoles.Admin);
        if (existingAdmins.Count > 0)
        {
            _logger.LogInformation(
                "An '{RoleName}' account already exists; skipping automatic creation of an additional Admin user.",
                AppRoles.Admin);
            return;
        }

        var adminUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email!,
            Email = email!,
            FirstName = firstName!,
            LastName = lastName!,
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var createUserResult = await _userManager.CreateAsync(adminUser, password!);
            if (!createUserResult.Succeeded)
            {
                var errors = FormatIdentityErrors(createUserResult);
                throw new InvalidOperationException(
                    $"Failed to create bootstrap Admin user '{email}': {errors}");
            }

            var addRoleResult = await _userManager.AddToRoleAsync(adminUser, AppRoles.Admin);
            if (!addRoleResult.Succeeded)
            {
                var errors = FormatIdentityErrors(addRoleResult);
                throw new InvalidOperationException(
                    $"Failed to assign '{AppRoles.Admin}' role to bootstrap Admin user '{email}': {errors}");
            }

            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Provisioned bootstrap Admin account '{Email}' with role '{RoleName}'.",
                email,
                AppRoles.Admin);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static string FormatIdentityErrors(IdentityResult result) =>
        string.Join("; ", result.Errors.Select(e => e.Description));
}
