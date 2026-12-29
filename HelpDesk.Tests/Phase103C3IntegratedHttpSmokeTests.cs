using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.DTOs.Audit;
using HelpDesk.API.DTOs.Assignments;
using HelpDesk.API.DTOs.Auth;
using HelpDesk.API.DTOs.TicketComments;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.DTOs.Users;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;
using Moq;
using Xunit.Abstractions;

namespace HelpDesk.Tests;

public sealed class Phase103C3IntegratedHttpSmokeTests : IAsyncLifetime
{
    private const string TestJwtKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";
    private readonly ITestOutputHelper _output;
    private readonly string _connectionString =
        HelpDesk.Tests.TestHelpers.SqlTestConnection.Create($"HelpDesk_Smoke_{Guid.NewGuid():N}");
    private readonly string _attachmentRoot =
        Path.Combine(Path.GetTempPath(), $"hd-smoke-{Guid.NewGuid():N}");

    private SmokeApiFactory _factory = null!;
    private HttpClient _client = null!;

    public Phase103C3IntegratedHttpSmokeTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed class SmokeApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _connectionString;
        private readonly string _attachmentRoot;

        public Mock<IAiProvider> AiProviderMock { get; } = new();
        public Mock<ISmtpEmailSender> SmtpMock { get; } = new();

        public SmokeApiFactory(string connectionString, string attachmentRoot)
        {
            _connectionString = connectionString;
            _attachmentRoot = attachmentRoot;

            AiProviderMock
                .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
                .Returns(async () =>
                {
                    await Task.Delay(350);
                    return new AiPriorityRecommendationOutput(TicketPriority.High, "Payroll delay advisory.", "smoke-model");
                });

            AiProviderMock
                .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AiTicketSummaryOutput("Concise smoke summary.", "smoke-model"));

            AiProviderMock
                .Setup(p => p.AnswerKnowledgeQuestionAsync(It.IsAny<AiKnowledgeAssistantInput>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AiKnowledgeAssistantOutput(
                    "Use Create Ticket to submit your request.",
                    CanAnswer: true,
                    SuggestCreateTicket: false,
                    CitedArticleIds: ["kb-raise-ticket"],
                    ModelName: "smoke-model"));

            AiProviderMock
                .Setup(p => p.RecommendAssigneesAsync(It.IsAny<AiAssignmentRecommendationInput>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AiAssignmentRecommendationOutput(
                    [new AiAssignmentRankedCandidateOutput("candidate_1", 1, "Lowest workload")],
                    "smoke-model"));

            SmtpMock
                .Setup(s => s.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
            builder.UseSetting("Jwt:Issuer", "HelpDesk.API");
            builder.UseSetting("Jwt:Audience", "HelpDesk.Client");
            builder.UseSetting("Jwt:Key", TestJwtKey);
            builder.UseSetting("Jwt:AccessTokenMinutes", "30");
            builder.UseSetting("AttachmentStorage:RootPath", _attachmentRoot);
            builder.UseSetting("Ai:Enabled", "true");
            builder.UseSetting("Ai:Provider", "Gemini");
            builder.UseSetting("Ai:BaseUrl", "https://api.example.com/v1/chat/completions");
            builder.UseSetting("Ai:Model", "smoke-model");
            builder.UseSetting("Ai:ApiKey", "smoke-secret");
            builder.UseSetting("Email:Enabled", "true");
            builder.UseSetting("Email:Host", "smtp.example.com");
            builder.UseSetting("Email:Port", "587");
            builder.UseSetting("Email:FromAddress", "noreply@helpdesk.local");
            builder.UseSetting("Email:FromName", "HelpDesk");
            builder.UseSetting("Email:Username", "smoke-user");
            builder.UseSetting("Email:Password", "smoke-only-password");
            builder.UseSetting("Email:MaxRetries", "1");
            builder.UseSetting("Email:RetryDelayMs", "10");
            builder.UseSetting("PublicApp:BaseUrl", "https://helpdesk.example.com");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAiProvider>();
                services.AddSingleton(AiProviderMock.Object);
                services.RemoveAll<ISmtpEmailSender>();
                services.AddSingleton(SmtpMock.Object);
            });
        }
    }

    public async Task InitializeAsync()
    {
        var dbOpts = new DbContextOptionsBuilder<HelpDeskDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        await using (var db = new HelpDeskDbContext(dbOpts))
        {
            await db.Database.MigrateAsync();
        }

        _factory = new SmokeApiFactory(_connectionString, _attachmentRoot);
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();

        var dbOpts = new DbContextOptionsBuilder<HelpDeskDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        await using var db = new HelpDeskDbContext(dbOpts);
        await db.Database.EnsureDeletedAsync();

        if (Directory.Exists(_attachmentRoot))
        {
            Directory.Delete(_attachmentRoot, recursive: true);
        }
    }

    private async Task<(Guid UserId, string Email, string Password)> SeedAccountAsync(string email, string role)
    {
        const string password = "Strong!Password123";
        await using var scope = _factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FirstName = role,
            LastName = "Smoke",
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var res = await userManager.CreateAsync(user, password);
        Assert.True(res.Succeeded);
        await userManager.AddToRoleAsync(user, role);

        if (role == AppRoles.Assignee)
        {
            db.AssigneeAvailabilities.Add(new AssigneeAvailability
            {
                Id = Guid.NewGuid(),
                AssigneeId = user.Id,
                IsAvailable = true,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        return (user.Id, email, password);
    }

    private async Task<(string Token, long ElapsedMs)> LoginAsync(string email, string password)
    {
        var sw = Stopwatch.StartNew();
        var resp = await _client.PostAsJsonAsync("/api/auth/login", new { email, password });
        sw.Stop();
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponseDto>();
        Assert.NotNull(auth);
        return (auth!.AccessToken, sw.ElapsedMilliseconds);
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return req;
    }

    [Fact]
    public async Task Http_ApiResponses_CarryAContentSecurityPolicy()
    {
        var resp = await _client.GetAsync("/api/tickets");

        Assert.True(resp.Headers.TryGetValues("Content-Security-Policy", out var values));
        var policy = string.Join(";", values);
        Assert.Contains("default-src 'none'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
    }

    [Fact]
    public async Task Http_TemporaryPassword_BlocksEverythingUntilPasswordIsChanged()
    {
        var (userId, email, password) = await SeedAccountAsync("forced-change@example.com", AppRoles.Requester);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var user = await db.Users.FirstAsync(u => u.Id == userId);
            user.MustChangePassword = true;
            await db.SaveChangesAsync();
        }

        var (oldToken, _) = await LoginAsync(email, password);

        // Blocked everywhere except password change, profile and sign-out.
        var blocked = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets", oldToken));
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        var blockedBody = await blocked.Content.ReadAsStringAsync();
        Assert.Contains("PASSWORD_CHANGE_REQUIRED", blockedBody);

        var me = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/auth/me", oldToken));
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var profile = await me.Content.ReadFromJsonAsync<CurrentUserDto>();
        Assert.True(profile!.MustChangePassword);

        var wrongCurrent = await _client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/change-password", oldToken,
            new { currentPassword = "Wrong!Password999", newPassword = "Brand!New2026x" }));
        Assert.Equal(HttpStatusCode.BadRequest, wrongCurrent.StatusCode);

        var changed = await _client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/change-password", oldToken,
            new { currentPassword = password, newPassword = "Brand!New2026x" }));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var newAuth = await changed.Content.ReadFromJsonAsync<AuthResponseDto>();
        Assert.NotNull(newAuth);
        Assert.False(newAuth!.User.MustChangePassword);

        var allowed = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets", newAuth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        // Changing the password signs out the old session.
        var oldAfterChange = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/auth/me", oldToken));
        Assert.Equal(HttpStatusCode.Unauthorized, oldAfterChange.StatusCode);
    }

    [Fact]
    public async Task Http_Logout_EndsOnlyThisSession()
    {
        var (_, email, password) = await SeedAccountAsync("two-sessions@example.com", AppRoles.Requester);
        var (laptop, _) = await LoginAsync(email, password);
        var (phone, _) = await LoginAsync(email, password);

        var logout = await _client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/logout", laptop));
        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);

        var laptopAfter = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/auth/me", laptop));
        Assert.Equal(HttpStatusCode.Unauthorized, laptopAfter.StatusCode);

        var phoneAfter = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/auth/me", phone));
        Assert.Equal(HttpStatusCode.OK, phoneAfter.StatusCode);
    }

    [Fact]
    public async Task Http_ForgotPassword_ReturnsTheSameResponseForUnknownAndKnownEmails()
    {
        await SeedAccountAsync("known-reset@example.com", AppRoles.Requester);

        var unknown = await _client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "ghost@example.com" });
        var known = await _client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "known-reset@example.com" });

        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await known.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Http_AuditLog_IsAdminOnly()
    {
        var (_, reqEmail, reqPass) = await SeedAccountAsync("audit-req@example.com", AppRoles.Requester);
        var (_, admEmail, admPass) = await SeedAccountAsync("audit-adm@example.com", AppRoles.Admin);
        var (reqToken, _) = await LoginAsync(reqEmail, reqPass);
        var (admToken, _) = await LoginAsync(admEmail, admPass);

        var denied = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/audit", reqToken));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var allowed = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/admin/audit", admToken));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        var page = await allowed.Content.ReadFromJsonAsync<AuditLogPageDto>();
        Assert.NotNull(page);
    }

    [Fact]
    public async Task EndToEnd_MultiRoleHttpWorkflow_AndPerformanceSmokeTest()
    {
        var (_, reqEmail, reqPass) = await SeedAccountAsync("smoke-req@example.com", AppRoles.Requester);
        var (_, otherReqEmail, otherReqPass) = await SeedAccountAsync("smoke-req2@example.com", AppRoles.Requester);
        var (asgId, asgEmail, asgPass) = await SeedAccountAsync("smoke-asg@example.com", AppRoles.Assignee);
        var (_, admEmail, admPass) = await SeedAccountAsync("smoke-adm@example.com", AppRoles.Admin);

        Guid subCategoryId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var sub = await db.SubCategories.FirstAsync(s => s.IsActive);
            subCategoryId = sub.Id;

            db.AssigneeCategoryMappings.Add(new AssigneeCategoryMapping
            {
                Id = Guid.NewGuid(),
                AssigneeId = asgId,
                SubCategoryId = subCategoryId,
                CreatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        // Anonymous request rejected
        var anonResp = await _client.GetAsync("/api/tickets");
        Assert.Equal(HttpStatusCode.Unauthorized, anonResp.StatusCode);

        // Logins + /api/auth/me
        var (reqToken, loginMs) = await LoginAsync(reqEmail, reqPass);
        var (otherReqToken, _) = await LoginAsync(otherReqEmail, otherReqPass);
        var (asgToken, _) = await LoginAsync(asgEmail, asgPass);
        var (admToken, _) = await LoginAsync(admEmail, admPass);

        var meResp = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/auth/me", reqToken));
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);

        // Requester forbidden on Admin endpoints
        var reqAdminUsers = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/users", reqToken));
        Assert.Equal(HttpStatusCode.Forbidden, reqAdminUsers.StatusCode);

        // Assignee forbidden on Admin-only endpoints
        var asgAdminUsers = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/users", asgToken));
        Assert.Equal(HttpStatusCode.Forbidden, asgAdminUsers.StatusCode);

        // Ticket creation (must complete without waiting for 350ms AI delay)
        var createSw = Stopwatch.StartNew();
        var createResp = await _client.SendAsync(Authorized(HttpMethod.Post, "/api/tickets", reqToken, new CreateTicketRequestDto
        {
            Title = "Integrated Smoke Ticket",
            Description = "Testing full pipeline with EMP 12345",
            SubCategoryId = subCategoryId
        }));
        createSw.Stop();
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var createdTicket = await createResp.Content.ReadFromJsonAsync<TicketResponseDto>();
        Assert.NotNull(createdTicket);

        // Other requester cannot view private ticket
        var otherGet = await _client.SendAsync(Authorized(HttpMethod.Get, $"/api/tickets/{createdTicket!.Id}", otherReqToken));
        Assert.Equal(HttpStatusCode.NotFound, otherGet.StatusCode);

        // Requester dashboard summary & ticket list
        var reqSumSw = Stopwatch.StartNew();
        var reqSumResp = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/requester-summary", reqToken));
        reqSumSw.Stop();
        Assert.Equal(HttpStatusCode.OK, reqSumResp.StatusCode);

        var listSw = Stopwatch.StartNew();
        var listResp = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets?page=1&pageSize=20", reqToken));
        listSw.Stop();
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);

        // Knowledge Assistant (Requester allowed, Admin forbidden)
        var kbResp = await _client.SendAsync(Authorized(HttpMethod.Post, "/api/ai/knowledge-assistant/ask", reqToken, new AskKnowledgeAssistantRequestDto
        {
            Question = "How do I raise a support ticket?"
        }));
        Assert.Equal(HttpStatusCode.OK, kbResp.StatusCode);
        var kbAdm = await _client.SendAsync(Authorized(HttpMethod.Post, "/api/ai/knowledge-assistant/ask", admToken, new AskKnowledgeAssistantRequestDto
        {
            Question = "How do I raise a support ticket?"
        }));
        Assert.Equal(HttpStatusCode.Forbidden, kbAdm.StatusCode);

        // Admin Smart Assignment Recommendation (advisory only) + Manual Assignment
        var recResp = await _client.SendAsync(Authorized(HttpMethod.Post, $"/api/ai/assignment/recommendations/{createdTicket.Id}", admToken));
        Assert.Equal(HttpStatusCode.OK, recResp.StatusCode);

        var assignSw = Stopwatch.StartNew();
        var assignResp = await _client.SendAsync(Authorized(HttpMethod.Put, $"/api/tickets/{createdTicket.Id}/assignment/manual", admToken, new ManualAssignTicketRequestDto
        {
            AssigneeId = asgId,
            AssignmentReason = "Smoke test assignment"
        }));
        assignSw.Stop();
        Assert.Equal(HttpStatusCode.OK, assignResp.StatusCode);

        // Assignee summary & status transition + summary + comment
        var asgSumSw = Stopwatch.StartNew();
        var asgSumResp = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/tickets/assignee-summary", asgToken));
        asgSumSw.Stop();
        Assert.Equal(HttpStatusCode.OK, asgSumResp.StatusCode);

        var statusResp = await _client.SendAsync(Authorized(HttpMethod.Patch, $"/api/tickets/{createdTicket.Id}/status", asgToken, new UpdateTicketStatusRequestDto
        {
            NewStatus = TicketStatus.InProgress,
            Remarks = "Investigating"
        }));
        Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);

        var commentResp = await _client.SendAsync(Authorized(HttpMethod.Post, $"/api/tickets/{createdTicket.Id}/comments", reqToken, new CreateTicketCommentRequestDto
        {
            Message = "Any update?",
            IsInternal = false
        }));
        Assert.Equal(HttpStatusCode.Created, commentResp.StatusCode);

        // Summary: Assignee allowed, Requester forbidden
        var sumAsg = await _client.SendAsync(Authorized(HttpMethod.Post, $"/api/tickets/{createdTicket.Id}/ai/summary", asgToken));
        Assert.Equal(HttpStatusCode.OK, sumAsg.StatusCode);
        var sumReq = await _client.SendAsync(Authorized(HttpMethod.Post, $"/api/tickets/{createdTicket.Id}/ai/summary", reqToken));
        Assert.Equal(HttpStatusCode.Forbidden, sumReq.StatusCode);

        // Admin paginated users & assignee-mappings & reports
        var usersResp = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/users?page=1&pageSize=20", admToken));
        Assert.Equal(HttpStatusCode.OK, usersResp.StatusCode);
        var usersPage = await usersResp.Content.ReadFromJsonAsync<UserListResponseDto>();
        Assert.True(usersPage!.TotalCount >= 4);

        var mappingsResp = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/assignee-mappings?page=1&pageSize=50", admToken));
        Assert.Equal(HttpStatusCode.OK, mappingsResp.StatusCode);

        // Wait briefly for background AI priority worker & EmailOutbox worker to finish
        var workerSw = Stopwatch.StartNew();
        var deadline = DateTime.UtcNow.AddSeconds(8);
        var aiCompleted = false;
        while (DateTime.UtcNow < deadline)
        {
            var prioResp = await _client.SendAsync(Authorized(HttpMethod.Get, $"/api/tickets/{createdTicket.Id}/ai/priority-recommendation", admToken));
            if (prioResp.StatusCode == HttpStatusCode.OK)
            {
                aiCompleted = true;
                break;
            }
            await Task.Delay(50);
        }
        workerSw.Stop();
        Assert.True(aiCompleted);

        // Logout revokes token immediately
        var logoutResp = await _client.SendAsync(Authorized(HttpMethod.Post, "/api/auth/logout", reqToken));
        Assert.Equal(HttpStatusCode.OK, logoutResp.StatusCode);

        var afterLogoutResp = await _client.SendAsync(Authorized(HttpMethod.Get, "/api/auth/me", reqToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogoutResp.StatusCode);

        _output.WriteLine($"SMOKE_TIMINGS_MS: Login={loginMs}, CreateTicket={createSw.ElapsedMilliseconds}, TicketList={listSw.ElapsedMilliseconds}, ReqSummary={reqSumSw.ElapsedMilliseconds}, AsgSummary={asgSumSw.ElapsedMilliseconds}, ManualAssign={assignSw.ElapsedMilliseconds}, BgAiReady={workerSw.ElapsedMilliseconds}");
    }
}
