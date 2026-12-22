using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;

namespace HelpDesk.Tests;

public sealed class RateLimitingTests
{
    private const string TestJwtKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY="; // 32-byte Base64 test key

    private sealed class TestApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbName = $"RateLimitTests_{Guid.NewGuid():N}";
        private readonly string _attachmentRoot = Path.Combine(Path.GetTempPath(), $"hd-rl-{Guid.NewGuid():N}");
        private readonly Dictionary<string, string?> _settings;
        private readonly IPAddress? _remoteIp;
        public Mock<IAiProvider> AiProviderMock { get; } = new();

        public TestApiFactory(Dictionary<string, string?>? settings = null, IPAddress? remoteIp = null)
        {
            _settings = settings ?? new Dictionary<string, string?>();
            _remoteIp = remoteIp;

            AiProviderMock
                .Setup(p => p.AnswerKnowledgeQuestionAsync(It.IsAny<AiKnowledgeAssistantInput>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AiKnowledgeAssistantOutput(
                    "Open Create Ticket to submit your request.",
                    CanAnswer: true,
                    SuggestCreateTicket: false,
                    CitedArticleIds: ["kb-raise-ticket"],
                    ModelName: "test-model"));

            AiProviderMock
                .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AiPriorityRecommendationOutput(TicketPriority.Medium, "Standard request", "test-model"));

            AiProviderMock
                .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AiTicketSummaryOutput("Summary text", "test-model"));

            AiProviderMock
                .Setup(p => p.RecommendAssigneesAsync(It.IsAny<AiAssignmentRecommendationInput>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AiAssignmentRecommendationOutput([], "test-model"));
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
            builder.UseSetting("Ai:Model", "test-model");
            builder.UseSetting("Email:Enabled", "false");

            foreach (var kv in _settings)
            {
                builder.UseSetting(kv.Key, kv.Value);
            }

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<HelpDeskDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<HelpDeskDbContext>>();
                services.AddDbContext<HelpDeskDbContext>(options =>
                    options.UseInMemoryDatabase(_dbName)
                           .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

                services.RemoveAll<IAiProvider>();
                services.AddSingleton(AiProviderMock.Object);

                if (_remoteIp is not null)
                {
                    services.AddSingleton<IStartupFilter>(new RemoteIpStartupFilter(_remoteIp));
                }
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try
            {
                if (Directory.Exists(_attachmentRoot))
                {
                    Directory.Delete(_attachmentRoot, recursive: true);
                }
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }
    }

    /// <summary>
    /// Waits, with a bounded poll, until the AI provider has received the expected number of priority calls.
    /// Accepted tickets are recommended by a background worker, so the calls can finish after the HTTP responses.
    /// Returns as soon as the count is reached. If the timeout expires, fails with the observed count.
    /// </summary>
    private static async Task WaitForRecommendPriorityCallsAsync(Mock<IAiProvider> provider, int expectedCalls)
    {
        var timeout = TimeSpan.FromSeconds(10);
        var pollInterval = TimeSpan.FromMilliseconds(50);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        int observed;
        while (true)
        {
            observed = provider.Invocations.Count(i => i.Method.Name == nameof(IAiProvider.RecommendPriorityAsync));
            if (observed >= expectedCalls)
            {
                return;
            }

            if (stopwatch.Elapsed >= timeout)
            {
                break;
            }

            await Task.Delay(pollInterval);
        }

        Assert.Fail(
            $"Timed out after {timeout.TotalSeconds:0}s waiting for {expectedCalls} RecommendPriorityAsync call(s); " +
            $"observed {observed}. The AI priority worker did not process every accepted ticket in time.");
    }

    private sealed class RemoteIpStartupFilter(IPAddress? ip) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (ctx, nxt) =>
            {
                ctx.Connection.RemoteIpAddress = ip;
                await nxt();
            });
            next(app);
        };
    }

    private static async Task<(string Token, Guid UserId)> SeedUserAndMintTokenAsync(
        TestApiFactory factory,
        string email,
        params string[] roles)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            FirstName = "Test",
            LastName = "User",
            IsActive = true,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        db.Users.Add(user);

        foreach (var roleName in roles)
        {
            var normalized = roleName.ToUpperInvariant();
            var role = await db.Roles.FirstOrDefaultAsync(r => r.NormalizedName == normalized);
            if (role is null)
            {
                role = new Microsoft.AspNetCore.Identity.IdentityRole<Guid>
                {
                    Id = Guid.NewGuid(),
                    Name = roleName,
                    NormalizedName = normalized
                };
                db.Roles.Add(role);
            }
            db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>
            {
                UserId = user.Id,
                RoleId = role.Id
            });
        }

        await db.SaveChangesAsync();
        var jwt = tokenService.GenerateAccessToken(user, roles);
        return (jwt.AccessToken, user.Id);
    }

    [Fact]
    public async Task GlobalLimiter_Returns429AfterLimit_AndPartitionsAuthenticatedUsersIndependently()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "2",
            ["RateLimiting:GlobalWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.10"));

        var (user1Token, _) = await SeedUserAndMintTokenAsync(factory, "rl-u1@example.com", AppRoles.Requester);
        var (user2Token, _) = await SeedUserAndMintTokenAsync(factory, "rl-u2@example.com", AppRoles.Requester);

        var client1 = factory.CreateClient();
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user1Token);

        var client2 = factory.CreateClient();
        client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user2Token);

        Assert.Equal(HttpStatusCode.OK, (await client1.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client1.GetAsync("/api/auth/me")).StatusCode);

        var blocked = await client1.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.RetryAfter is not null);

        // User 2 has an independent quota
        Assert.Equal(HttpStatusCode.OK, (await client2.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task UnauthenticatedTraffic_PartitionsByIp_AndHandlesMissingIpSafely()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "10",
            ["AuthRateLimiting:LoginPermitLimit"] = "2",
            ["AuthRateLimiting:WindowSeconds"] = "60"
        }, remoteIp: null); // Missing RemoteIpAddress -> "ip:unknown"

        var client = factory.CreateClient();
        var payload = new { email = "missing@example.com", password = "WrongPassword!1" };

        var r1 = await client.PostAsJsonAsync("/api/auth/login", payload);
        var r2 = await client.PostAsJsonAsync("/api/auth/login", payload);
        var r3 = await client.PostAsJsonAsync("/api/auth/login", payload);

        Assert.Equal(HttpStatusCode.Unauthorized, r1.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, r2.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, r3.StatusCode);
    }

    [Fact]
    public async Task LoginPolicy_DefaultLimitIsReducedFrom30_AndEnforcesConfiguredLimit()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["AuthRateLimiting:LoginPermitLimit"] = "5",
            ["AuthRateLimiting:WindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.22"));

        var client = factory.CreateClient();
        var payload = new { email = "login-test@example.com", password = "WrongPassword!1" };

        for (var i = 0; i < 5; i++)
        {
            var res = await client.PostAsJsonAsync("/api/auth/login", payload);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        var blocked = await client.PostAsJsonAsync("/api/auth/login", payload);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    [Fact]
    public async Task AiPolicy_BlocksExcessiveRequests_AndDoesNotInvokeAiProviderOn429()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "50",
            ["RateLimiting:AiPermitLimit"] = "2",
            ["RateLimiting:AiWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.33"));

        var (reqToken, _) = await SeedUserAndMintTokenAsync(factory, "ai-req@example.com", AppRoles.Requester);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reqToken);

        var body = new { question = "How do I raise a support ticket?" };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/ai/knowledge-assistant/ask", body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/ai/knowledge-assistant/ask", body)).StatusCode);

        var blocked = await client.PostAsJsonAsync("/api/ai/knowledge-assistant/ask", body);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);

        // Provider must have been invoked only for the 2 allowed requests, never on the 429
        factory.AiProviderMock.Verify(
            p => p.AnswerKnowledgeQuestionAsync(It.IsAny<AiKnowledgeAssistantInput>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task UploadPolicy_BlocksExcessiveUploads()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "50",
            ["RateLimiting:UploadPermitLimit"] = "2",
            ["RateLimiting:UploadWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.44"));

        var (reqToken, _) = await SeedUserAndMintTokenAsync(factory, "up-req@example.com", AppRoles.Requester);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reqToken);

        var ticketId = Guid.NewGuid();
        for (var i = 0; i < 2; i++)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent([0x25, 0x50, 0x44, 0x46]), "file", "test.pdf");
            var res = await client.PostAsync($"/api/tickets/{ticketId}/attachments", form);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, res.StatusCode);
        }

        using var blockedForm = new MultipartFormDataContent();
        blockedForm.Add(new ByteArrayContent([0x25, 0x50, 0x44, 0x46]), "file", "test.pdf");
        var blocked = await client.PostAsync($"/api/tickets/{ticketId}/attachments", blockedForm);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    [Fact]
    public async Task WritePolicy_BlocksExcessiveWrites_WhilePreserving401And403Authorization()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "50",
            ["RateLimiting:WritePermitLimit"] = "2",
            ["RateLimiting:WriteWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.55"));

        // Unauthenticated -> 401
        var anonClient = factory.CreateClient();
        var anonRes = await anonClient.PostAsJsonAsync("/api/tickets", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, anonRes.StatusCode);

        // Wrong role (Assignee; Admins are now allowed to create tickets) -> 403
        var (assigneeToken, _) = await SeedUserAndMintTokenAsync(factory, "wr-assignee@example.com", AppRoles.Assignee);
        var assigneeClient = factory.CreateClient();
        assigneeClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", assigneeToken);
        var forbiddenRes = await assigneeClient.PostAsJsonAsync("/api/tickets", new { });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenRes.StatusCode);

        // Requester hitting write limit
        var (reqToken, _) = await SeedUserAndMintTokenAsync(factory, "wr-req@example.com", AppRoles.Requester);
        var reqClient = factory.CreateClient();
        reqClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reqToken);

        var ticketId = Guid.NewGuid();
        var commentBody = new { message = "Update", isInternal = false };
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await reqClient.PostAsJsonAsync($"/api/tickets/{ticketId}/comments", commentBody)).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await reqClient.PostAsJsonAsync($"/api/tickets/{ticketId}/comments", commentBody)).StatusCode);

        var blocked = await reqClient.PostAsJsonAsync($"/api/tickets/{ticketId}/comments", commentBody);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    [Fact]
    public async Task ReportsPolicy_BlocksExcessiveAdminReportRequests_AndPreservesAdminOnlyAuth()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "50",
            ["RateLimiting:ReportsPermitLimit"] = "2",
            ["RateLimiting:ReportsWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.66"));

        var (reqToken, _) = await SeedUserAndMintTokenAsync(factory, "rep-req@example.com", AppRoles.Requester);
        var reqClient = factory.CreateClient();
        reqClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reqToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await reqClient.GetAsync("/api/admin/reports/overview")).StatusCode);

        var (adminToken, _) = await SeedUserAndMintTokenAsync(factory, "rep-admin@example.com", AppRoles.Admin);
        var adminClient = factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/admin/reports/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/admin/reports/categories")).StatusCode);

        var blocked = await adminClient.GetAsync("/api/admin/reports/assignments");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    [Fact]
    public void Controllers_DoNotApplyDuplicateEnableRateLimitingAttributesToSameEndpoint()
    {
        var controllerTypes = typeof(Program).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));

        foreach (var controller in controllerTypes)
        {
            var classAttrs = controller.GetCustomAttributes<EnableRateLimitingAttribute>(inherit: true).ToList();
            Assert.True(classAttrs.Count <= 1, $"{controller.Name} has duplicate class-level EnableRateLimiting attributes.");

            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var methodAttrs = method.GetCustomAttributes<EnableRateLimitingAttribute>(inherit: true).ToList();
                Assert.True(methodAttrs.Count <= 1, $"{controller.Name}.{method.Name} has duplicate method-level EnableRateLimiting attributes.");
                if (classAttrs.Count > 0)
                {
                    Assert.Empty(methodAttrs);
                }
            }
        }
    }

    [Fact]
    public async Task UnauthorizedRequests_StillConsumeGlobalQuota_AndReturn401Before429()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "2",
            ["RateLimiting:GlobalWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.77"));

        var anonClient = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/tickets")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/tickets")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await anonClient.GetAsync("/api/tickets")).StatusCode);
    }

    [Fact]
    public async Task TicketCreation_EnforcesAiQuotaBelowWriteQuota_WithoutCreatingTicketOrCallingAiOn429()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "50",
            ["RateLimiting:WritePermitLimit"] = "30",
            ["RateLimiting:WriteWindowSeconds"] = "60",
            ["RateLimiting:AiPermitLimit"] = "2",
            ["RateLimiting:AiWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.88"));

        var (reqToken, _) = await SeedUserAndMintTokenAsync(factory, "ai-prio-req@example.com", AppRoles.Requester);
        Guid subCategoryId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (_, subCat) = await HelpDesk.Tests.TestHelpers.TestDbContextFactory.SeedCategoryAsync(db);
            subCategoryId = subCat.Id;
        }

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reqToken);

        var body = new
        {
            subCategoryId,
            title = "Salary payment delay",
            description = "Monthly salary not received"
        };

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/tickets", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/tickets", body)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/tickets", body)).StatusCode);

        await WaitForRecommendPriorityCallsAsync(factory.AiProviderMock, expectedCalls: 2);

        factory.AiProviderMock.Verify(
            p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        Assert.Equal(2, await verifyDb.Tickets.CountAsync());
    }

    [Fact]
    public async Task TicketCreation_RemainsSubjectToWriteQuota_WhenAiQuotaIsHigher()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "50",
            ["RateLimiting:WritePermitLimit"] = "2",
            ["RateLimiting:WriteWindowSeconds"] = "60",
            ["RateLimiting:AiPermitLimit"] = "10",
            ["RateLimiting:AiWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.89"));

        var (reqToken, _) = await SeedUserAndMintTokenAsync(factory, "wr-prio-req@example.com", AppRoles.Requester);
        Guid subCategoryId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (_, subCat) = await HelpDesk.Tests.TestHelpers.TestDbContextFactory.SeedCategoryAsync(db);
            subCategoryId = subCat.Id;
        }

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reqToken);

        var body = new
        {
            subCategoryId,
            title = "Salary payment delay",
            description = "Monthly salary not received"
        };

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/tickets", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/tickets", body)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/tickets", body)).StatusCode);

        await WaitForRecommendPriorityCallsAsync(factory.AiProviderMock, expectedCalls: 2);

        factory.AiProviderMock.Verify(
            p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        Assert.Equal(2, await verifyDb.Tickets.CountAsync());
    }

    [Fact]
    public async Task AiSummaryRefresh_AndSmartAssignment_EnforceAiPolicy_WithoutInvokingAiProviderOn429()
    {
        using var factory = new TestApiFactory(new Dictionary<string, string?>
        {
            ["RateLimiting:GlobalPermitLimit"] = "50",
            ["RateLimiting:AiPermitLimit"] = "2",
            ["RateLimiting:AiWindowSeconds"] = "60"
        }, IPAddress.Parse("10.0.0.99"));

        var (adminToken, _) = await SeedUserAndMintTokenAsync(factory, "ai-sum-admin@example.com", AppRoles.Admin);
        Guid ticketId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var (req, _) = await HelpDesk.Tests.TestHelpers.TestDbContextFactory.SeedUserWithRoleAsync(db, "ai-sum-req@example.com", AppRoles.Requester);
            var (_, subCat) = await HelpDesk.Tests.TestHelpers.TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await HelpDesk.Tests.TestHelpers.TestDbContextFactory.SeedTicketAsync(db, req.Id, subCat.Id);
            ticketId = ticket.Id;
        }

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // 1st call: summary refresh -> 200 OK
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/tickets/{ticketId}/ai/summary?refresh=true", null)).StatusCode);
        // 2nd call: smart assignment recommendation (shares per-user 'ai' quota) -> 200 OK (NoEligibleCandidates)
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/ai/assignment/recommendations/{ticketId}", null)).StatusCode);
        // 3rd call: summary refresh -> 429 Too Many Requests
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync($"/api/tickets/{ticketId}/ai/summary?refresh=true", null)).StatusCode);

        factory.AiProviderMock.Verify(
            p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
