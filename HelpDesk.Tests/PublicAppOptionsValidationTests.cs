using HelpDesk.API.Data;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Background;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HelpDesk.Tests;

/// <summary>
/// Rules for PublicApp:BaseUrl, which becomes the host of password-reset links. The unit tests check the rule
/// directly; the startup tests check that a host with a bad value refuses to start.
/// </summary>
public sealed class PublicAppOptionsValidationTests
{
    private const string TestJwtKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="; // 32-byte Base64 test key

    [Theory]
    [InlineData("https://helpdesk.example.com")]
    [InlineData("https://helpdesk.example.com/app")]
    [InlineData("http://localhost:4200")]
    [InlineData("http://LOCALHOST:4200")]
    [InlineData("http://127.0.0.1:4200")]
    [InlineData("http://[::1]:4200")]
    [InlineData("")]
    [InlineData("   ")]
    public void AllowedValues_PassTheRule(string value)
    {
        Assert.True(PublicAppOptions.IsAllowedBaseUrl(value));
    }

    [Fact]
    public void NullValue_PassesTheRule_BecauseTheLinkIsNotConfigured()
    {
        // An unset value is handled by PasswordResetMailer, which logs a warning and sends nothing.
        Assert.True(PublicAppOptions.IsAllowedBaseUrl(null));
    }

    [Theory]
    [InlineData("http://helpdesk.example.com")]        // plain HTTP on a public host
    [InlineData("http://192.168.1.10:4200")]           // private network address is not loopback
    [InlineData("http://localhost.evil.example")]      // loopback look-alike
    [InlineData("http://127.0.0.1.evil.example")]      // loopback look-alike
    [InlineData("ftp://helpdesk.example.com")]         // unsupported scheme
    [InlineData("javascript:alert(1)")]                // unsupported scheme
    [InlineData("localhost:4200")]                     // parses as an unknown scheme, not a host
    [InlineData("not a url")]                          // malformed
    [InlineData("https://")]                           // no host
    [InlineData("https://user:pass@helpdesk.example.com")] // credentials in the URL
    [InlineData("https://helpdesk.example.com/?x=1")]  // query string
    [InlineData("https://helpdesk.example.com/#frag")] // fragment
    public void RejectedValues_FailTheRule(string value)
    {
        Assert.False(PublicAppOptions.IsAllowedBaseUrl(value));
    }

    [Fact]
    public void Startup_RejectsNonLocalhostHttpBaseUrl_WithoutEchoingTheValue()
    {
        using var factory = new StartupFactory("http://helpdesk.example.com");

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var text = ex.ToString();
        Assert.Contains("PublicApp:BaseUrl", text);
        Assert.DoesNotContain("helpdesk.example.com", text);
    }

    [Fact]
    public void Startup_RejectsUnsupportedScheme()
    {
        using var factory = new StartupFactory("ftp://helpdesk.example.com");

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("PublicApp:BaseUrl", ex.ToString());
    }

    [Fact]
    public void Startup_AcceptsHttpsBaseUrl()
    {
        using var factory = new StartupFactory("https://helpdesk.example.com");

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Fact]
    public void Startup_AcceptsLocalhostHttpBaseUrl()
    {
        using var factory = new StartupFactory("http://localhost:4200");

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Fact]
    public void Validator_EmailEnabled_RequiresAConfiguredBaseUrl()
    {
        var validator = new PublicAppOptionsValidator(Options.Create(new EmailOptions { Enabled = true }));

        var result = validator.Validate(null, new PublicAppOptions { BaseUrl = "" });

        Assert.True(result.Failed);
        Assert.Contains("PublicApp:BaseUrl", result.FailureMessage);
    }

    [Fact]
    public void Validator_EmailDisabled_AllowsAnEmptyBaseUrl()
    {
        var validator = new PublicAppOptionsValidator(Options.Create(new EmailOptions { Enabled = false }));

        var result = validator.Validate(null, new PublicAppOptions { BaseUrl = "" });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validator_FailureMessages_NeverEchoTheConfiguredValue()
    {
        const string secretLookingValue = "https://user:hunter2@helpdesk.example.com/?token=abc";
        var validator = new PublicAppOptionsValidator(Options.Create(new EmailOptions { Enabled = true }));

        var result = validator.Validate(null, new PublicAppOptions { BaseUrl = secretLookingValue });

        Assert.True(result.Failed);
        Assert.DoesNotContain("hunter2", result.FailureMessage);
        Assert.DoesNotContain("token=abc", result.FailureMessage);
        Assert.DoesNotContain("helpdesk.example.com", result.FailureMessage);
    }

    [Fact]
    public void Startup_EmailEnabled_WithValidHttpsBaseUrl_StartsSuccessfully()
    {
        using var factory = new StartupFactory("https://helpdesk.example.com", emailEnabled: true);

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Fact]
    public void Startup_EmailEnabled_WithEmptyBaseUrl_Fails()
    {
        using var factory = new StartupFactory("", emailEnabled: true);

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("PublicApp:BaseUrl", ex.ToString());
    }

    [Fact]
    public void Startup_EmailEnabled_WithNonLocalhostHttpBaseUrl_Fails()
    {
        using var factory = new StartupFactory("http://helpdesk.example.com", emailEnabled: true);

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("PublicApp:BaseUrl", ex.ToString());
        Assert.DoesNotContain("helpdesk.example.com", ex.ToString());
    }

    [Fact]
    public void Startup_EmailDisabled_WithEmptyBaseUrl_StartsSuccessfully()
    {
        using var factory = new StartupFactory("", emailEnabled: false);

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Fact]
    public void Startup_EmailDisabled_WithValidHttpsBaseUrl_StartsSuccessfully()
    {
        using var factory = new StartupFactory("https://helpdesk.example.com", emailEnabled: false);

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Fact]
    public void Startup_EmailEnabled_WithLocalhostHttpBaseUrl_StartsSuccessfully()
    {
        // Local development: SMTP on and the web app on localhost.
        using var factory = new StartupFactory("http://localhost:4200", emailEnabled: true);

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    private sealed class StartupFactory : WebApplicationFactory<Program>
    {
        private readonly string _baseUrl;
        private readonly bool _emailEnabled;
        private readonly string _attachmentRoot = Path.Combine(Path.GetTempPath(), $"hd-publicapp-{Guid.NewGuid():N}");

        public StartupFactory(string baseUrl, bool emailEnabled = false)
        {
            _baseUrl = baseUrl;
            _emailEnabled = emailEnabled;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(localdb)\\mssqllocaldb;Database=UnusedTestDb;");
            builder.UseSetting("Jwt:Key", TestJwtKey);
            builder.UseSetting("Jwt:Issuer", "HelpDesk.API");
            builder.UseSetting("Jwt:Audience", "HelpDesk.Client");
            builder.UseSetting("Jwt:AccessTokenMinutes", "30");
            builder.UseSetting("AttachmentStorage:RootPath", _attachmentRoot);
            builder.UseSetting("Ai:Enabled", "true");
            builder.UseSetting("Ai:ApiKey", "test-key");
            builder.UseSetting("Ai:BaseUrl", "https://api.example.com/v1");
            builder.UseSetting("PublicApp:BaseUrl", _baseUrl);

            // Placeholder SMTP values for startup validation only. No connection is made and no real credential is used.
            builder.UseSetting("Email:Enabled", _emailEnabled ? "true" : "false");
            builder.UseSetting("Email:Host", "smtp.test.invalid");
            builder.UseSetting("Email:Port", "587");
            builder.UseSetting("Email:SecureSocketOptions", "StartTls");
            builder.UseSetting("Email:FromAddress", "helpdesk-test@example.com");
            builder.UseSetting("Email:FromName", "HelpDesk Test");
            builder.UseSetting("Email:Username", "test-user");
            builder.UseSetting("Email:Password", "test-only-password");

            // Use an isolated in-memory database and disable DB-polling background workers so
            // startup-validation tests don't hit Program.cs's 2+4+8s seeding retry loop against
            // a nonexistent LocalDB. All ValidateOnStart() checks still run unchanged.
            var dbName = $"PublicAppStartup_{Guid.NewGuid():N}";
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<HelpDeskDbContext>>();
                services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<HelpDeskDbContext>>();
                services.AddDbContext<HelpDeskDbContext>(options =>
                    options.UseInMemoryDatabase(dbName)
                           .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

                var workersToRemove = services
                    .Where(d => d.ServiceType == typeof(IHostedService) &&
                                d.ImplementationType is not null &&
                                (d.ImplementationType == typeof(EmailOutboxHostedService) ||
                                 d.ImplementationType == typeof(AiPriorityRecommendationHostedService) ||
                                 d.ImplementationType == typeof(TicketReminderHostedService)))
                    .ToList();

                foreach (var descriptor in workersToRemove)
                {
                    services.Remove(descriptor);
                }
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (Directory.Exists(_attachmentRoot))
            {
                Directory.Delete(_attachmentRoot, recursive: true);
            }
        }
    }
}
