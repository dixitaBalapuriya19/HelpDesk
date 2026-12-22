using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.DTOs.Assignments;
using HelpDesk.API.DTOs.Users;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.API.Services.Knowledge;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace HelpDesk.Tests;

public sealed class Phase103C2SecurityAndPaginationTests
{
    [Fact]
    public void ReverseProxyOptions_Validation_RejectsInvalidIpOrCidr()
    {
        var valid = new ReverseProxyOptions
        {
            Enabled = true,
            KnownProxies = ["10.0.0.1"],
            KnownNetworks = ["10.0.0.0/8"],
            ForwardLimit = 1,
            EnableHsts = true,
            HstsMaxAgeDays = 365
        };
        valid.Validate();

        var badIp = new ReverseProxyOptions { Enabled = true, KnownProxies = ["not-an-ip"] };
        Assert.Throws<InvalidOperationException>(() => badIp.Validate());

        var badCidr = new ReverseProxyOptions { Enabled = true, KnownNetworks = ["10.0.0.0/99"] };
        Assert.Throws<InvalidOperationException>(() => badCidr.Validate());
    }

    [Fact]
    public async Task ForwardedHeaders_TrustedProxyUpdatesIpAndProto_UntrustedProxyIgnored()
    {
        var trustedBuilder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        trustedBuilder.WebHost.UseTestServer();
        trustedBuilder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownProxies.Add(IPAddress.Parse("10.10.10.10"));
        });
        trustedBuilder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
        trustedBuilder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("ip-test", ctx =>
                System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 1,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
        });

        await using var app = trustedBuilder.Build();
        app.UseForwardedHeaders();
        app.UseHsts();
        app.UseRateLimiter();
        app.MapGet("/probe", (Microsoft.AspNetCore.Http.HttpContext ctx) => new
        {
            ip = ctx.Connection.RemoteIpAddress?.ToString(),
            isHttps = ctx.Request.IsHttps
        }).RequireRateLimiting("ip-test");

        await app.StartAsync();
        var server = app.GetTestServer();
        var client = server.CreateClient();

        // 1. Trusted proxy IP (10.10.10.10) -> X-Forwarded-For & X-Forwarded-Proto honored
        var req1 = new HttpRequestMessage(HttpMethod.Get, "/probe");
        req1.Headers.Add("X-Forwarded-For", "203.0.113.5");
        req1.Headers.Add("X-Forwarded-Proto", "https");
        var ctx1 = await server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = IPAddress.Parse("10.10.10.10");
            c.Request.Method = "GET";
            c.Request.Host = new HostString("helpdesk.example.com");
            c.Request.Path = "/probe";
            c.Request.Headers["X-Forwarded-For"] = "203.0.113.5";
            c.Request.Headers["X-Forwarded-Proto"] = "https";
        });
        Assert.Equal(StatusCodes.Status200OK, ctx1.Response.StatusCode);
        Assert.True(ctx1.Response.Headers.ContainsKey("Strict-Transport-Security"));

        // Second request from same forwarded client IP (203.0.113.5) hits rate limit (429)
        var ctx2 = await server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = IPAddress.Parse("10.10.10.10");
            c.Request.Method = "GET";
            c.Request.Host = new HostString("helpdesk.example.com");
            c.Request.Path = "/probe";
            c.Request.Headers["X-Forwarded-For"] = "203.0.113.5";
            c.Request.Headers["X-Forwarded-Proto"] = "https";
        });
        Assert.Equal(StatusCodes.Status429TooManyRequests, ctx2.Response.StatusCode);

        // 2. Untrusted proxy IP (192.0.2.99) -> X-Forwarded-For spoofed as 203.0.113.5 is ignored, uses 192.0.2.99!
        var ctx3 = await server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.99");
            c.Request.Method = "GET";
            c.Request.Path = "/probe";
            c.Request.Headers["X-Forwarded-For"] = "203.0.113.5";
            c.Request.Headers["X-Forwarded-Proto"] = "https";
        });
        Assert.Equal(StatusCodes.Status200OK, ctx3.Response.StatusCode);
        Assert.False(ctx3.Request.IsHttps);
    }

    [Fact]
    public async Task AuthService_LogoutAsync_RevokesOnlyTheCurrentSession_AndKeepsSecurityStamp()
    {
        var dbName = $"HelpDeskAuthLogout_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<HelpDeskDbContext>(o =>
            o.UseInMemoryDatabase(dbName)
             .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<HelpDeskDbContext>()
            .AddDefaultTokenProviders();

        await using var sp = services.BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var (user, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "logout-user@example.com", AppRoles.Requester);
        var originalStamp = user.SecurityStamp;

        var jwtOptions = Options.Create(new JwtOptions
        {
            Issuer = "HelpDesk.API",
            Audience = "HelpDesk.Client",
            Key = Convert.ToBase64String(new byte[32]),
            AccessTokenMinutes = 30
        });
        var tokenService = new JwtTokenService(jwtOptions);
        var (token, _) = tokenService.GenerateAccessToken(user, [AppRoles.Requester]);
        Assert.False(string.IsNullOrWhiteSpace(token));

        var signInMock = new Mock<SignInManager<ApplicationUser>>(
            userManager,
            new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            new Mock<IUserClaimsPrincipalFactory<ApplicationUser>>().Object,
            Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            new Microsoft.AspNetCore.Authentication.AuthenticationSchemeProvider(Options.Create(new Microsoft.AspNetCore.Authentication.AuthenticationOptions())),
            new DefaultUserConfirmation<ApplicationUser>());

        var authService = new AuthService(
            userManager,
            signInMock.Object,
            tokenService,
            db,
            new Mock<IPasswordResetMailer>().Object,
            NullLogger<AuthService>.Instance);

        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(token);
        var tokenId = Guid.Parse(jwt.Id);

        var loggedOut = await authService.LogoutAsync(user.Id, tokenId, jwt.ValidTo);
        Assert.True(loggedOut);

        // Only this session is revoked. The stamp is unchanged, so other sessions of the user stay valid.
        var reloaded = await db.Users.AsNoTracking().FirstAsync(u => u.Id == user.Id);
        Assert.Equal(originalStamp, reloaded.SecurityStamp);
        Assert.True(await db.RevokedTokens.AnyAsync(t => t.TokenId == tokenId));
    }

    [Fact]
    public void AttachmentValidation_RejectsLegacyDocAndXls_AndAllowsValidModernFormats()
    {
        var allowed = AttachmentStorageOptions.DefaultAllowedExtensions;

        // Legacy .doc and .xls must be rejected
        Assert.False(AttachmentValidationHelper.TryValidateFileNameAndExtension(
            "legacy.doc", allowed, out _, out _, out _, out var docError));
        Assert.Contains("Legacy binary Office formats", docError);

        Assert.False(AttachmentValidationHelper.TryValidateFileNameAndExtension(
            "legacy.xls", allowed, out _, out _, out _, out var xlsError));
        Assert.Contains("Legacy binary Office formats", xlsError);

        // Executable disguised as PDF must be rejected
        Assert.False(AttachmentValidationHelper.TryValidateFileNameAndExtension(
            "payload.exe.pdf", allowed, out _, out _, out _, out _));

        // Valid .pdf and .docx filenames pass
        Assert.True(AttachmentValidationHelper.TryValidateFileNameAndExtension(
            "payslip.pdf", allowed, out _, out _, out _, out _));
        Assert.True(AttachmentValidationHelper.TryValidateFileNameAndExtension(
            "report.docx", allowed, out _, out _, out _, out _));

        // Valid PDF header passes, MZ executable renamed to .pdf fails signature check
        Assert.True(AttachmentValidationHelper.MatchesFileSignature(".pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n")));
        Assert.False(AttachmentValidationHelper.MatchesFileSignature(".pdf", [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00]));

        // Valid minimal .docx ZIP passes, malformed ZIP fails OOXML validation
        var tempDocx = Path.GetTempFileName();
        var tempBad = Path.GetTempFileName();
        try
        {
            using (var fs = File.Create(tempDocx))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                zip.CreateEntry("[Content_Types].xml");
                zip.CreateEntry("word/document.xml");
            }
            Assert.True(AttachmentValidationHelper.ValidateOoxmlContainer(tempDocx, ".docx"));

            File.WriteAllBytes(tempBad, [0x50, 0x4B, 0x03, 0x04, 0x00, 0x00, 0x00, 0x00]);
            Assert.False(AttachmentValidationHelper.ValidateOoxmlContainer(tempBad, ".docx"));
        }
        finally
        {
            File.Delete(tempDocx);
            File.Delete(tempBad);
        }
    }

    [Fact]
    public void AiRedactionHelper_MasksNewEdgeCases_AndPreservesNormalText()
    {
        // Positive cases
        var panSpaced = AiRedactionHelper.Redact("My PAN is ABCDE 1234 F and ABCDE-1234-F.");
        Assert.DoesNotContain("ABCDE 1234 F", panSpaced);
        Assert.DoesNotContain("ABCDE-1234-F", panSpaced);

        var indianPhones = AiRedactionHelper.Redact("Call +91 9876 543 210 or landline 011-23456789.");
        Assert.DoesNotContain("9876 543 210", indianPhones);
        Assert.DoesNotContain("23456789", indianPhones);

        var cards = AiRedactionHelper.Redact("Card 4111.1111.1111.1111 and 4111111111111111.");
        Assert.DoesNotContain("4111", cards);
        Assert.Contains("[REDACTED_CARD]", cards);

        var empCodes = AiRedactionHelper.Redact("Staff EMP 12345 and EMP-A9012.");
        Assert.DoesNotContain("12345", empCodes);
        Assert.DoesNotContain("A9012", empCodes);

        // Negative cases (normal ticket text must remain intact)
        var normal = AiRedactionHelper.Redact("I have not received my December 2026 reimbursement update yet.");
        Assert.Contains("December 2026", normal);
        Assert.Contains("reimbursement update", normal);
    }

    [Fact]
    public async Task AllFourAiFeatures_RedactSensitiveDataBeforeCallingAiProvider()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin-red@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req-red@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg-red@example.com", AppRoles.Assignee);
        var (_, sub) = await TestDbContextFactory.SeedCategoryAsync(db);

        db.AssigneeCategoryMappings.Add(new AssigneeCategoryMapping
        {
            Id = Guid.NewGuid(),
            AssigneeId = assignee.Id,
            SubCategoryId = sub.Id,
            CreatedAtUtc = DateTimeOffset.UtcNow
        });
        db.AssigneeAvailabilities.Add(new AssigneeAvailability
        {
            Id = Guid.NewGuid(),
            AssigneeId = assignee.Id,
            IsAvailable = true,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        });

        var ticket = new Ticket
        {
            Id = Guid.NewGuid(),
            TicketNumber = "HD-RED-001",
            Title = "Issue for EMP 98765",
            Description = "PAN ABCDE 1234 F and phone +91 9876 543 210",
            RequesterId = requester.Id,
            AssignedToId = assignee.Id,
            SubCategoryId = sub.Id,
            Priority = TicketPriority.Medium,
            Status = TicketStatus.New,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        var capturedPayloads = new List<string>();
        var aiProviderMock = new Mock<IAiProvider>();
        aiProviderMock
            .Setup(p => p.RecommendPriorityAsync(It.IsAny<AiPriorityRecommendationInput>(), It.IsAny<CancellationToken>()))
            .Callback<AiPriorityRecommendationInput, CancellationToken>((inp, _) => capturedPayloads.Add($"{inp.RedactedTitle}|{inp.RedactedDescription}"))
            .ReturnsAsync(new AiPriorityRecommendationOutput(TicketPriority.High, "Ok", "m"));
        aiProviderMock
            .Setup(p => p.SummarizeTicketAsync(It.IsAny<AiTicketSummaryInput>(), It.IsAny<CancellationToken>()))
            .Callback<AiTicketSummaryInput, CancellationToken>((inp, _) => capturedPayloads.Add($"{inp.RedactedTitle}|{inp.RedactedDescription}"))
            .ReturnsAsync(new AiTicketSummaryOutput("Summary", "m"));
        aiProviderMock
            .Setup(p => p.AnswerKnowledgeQuestionAsync(It.IsAny<AiKnowledgeAssistantInput>(), It.IsAny<CancellationToken>()))
            .Callback<AiKnowledgeAssistantInput, CancellationToken>((inp, _) => capturedPayloads.Add(inp.RedactedQuestion))
            .ReturnsAsync(new AiKnowledgeAssistantOutput("Answer", true, false, ["kb-raise-ticket"], "m"));
        aiProviderMock
            .Setup(p => p.RecommendAssigneesAsync(It.IsAny<AiAssignmentRecommendationInput>(), It.IsAny<CancellationToken>()))
            .Callback<AiAssignmentRecommendationInput, CancellationToken>((inp, _) => capturedPayloads.Add($"{inp.RedactedTitle}|{inp.RedactedDescription}|{string.Join(',', inp.Candidates.Select(c => c.CandidateKey))}"))
            .ReturnsAsync(new AiAssignmentRecommendationOutput([new AiAssignmentRankedCandidateOutput("candidate_1", 1, "Lowest workload")], "m"));

        var aiOptions = Options.Create(new AiOptions { Enabled = true, ApiKey = "k", BaseUrl = "https://api.example.com", Model = "m" });
        var aiTicketService = new AiTicketService(db, aiProviderMock.Object, new Mock<INotificationService>().Object, aiOptions, NullLogger<AiTicketService>.Instance);
        await aiTicketService.ProcessPriorityRecommendationWorkAsync(ticket.Id);
        await aiTicketService.GenerateOrRefreshSummaryAsync(ticket.Id, refresh: true, admin.Id);

        var kbService = new KnowledgeAssistantService(new HelpDeskKnowledgeRetrievalService(), aiProviderMock.Object, aiOptions, NullLogger<KnowledgeAssistantService>.Instance);
        await kbService.AskAsync(new AskKnowledgeAssistantRequestDto
        {
            Question = "How do I attach documents for EMP 98765 with PAN ABCDE 1234 F?"
        });

        var assignRecService = new AssignmentRecommendationService(db, aiProviderMock.Object, aiOptions, NullLogger<AssignmentRecommendationService>.Instance);
        await assignRecService.RecommendAsync(ticket.Id, admin.Id);

        Assert.Equal(4, capturedPayloads.Count);
        foreach (var payload in capturedPayloads)
        {
            Assert.DoesNotContain("98765", payload);
            Assert.DoesNotContain("ABCDE 1234 F", payload);
            Assert.DoesNotContain("9876 543 210", payload);
        }
        Assert.DoesNotContain(assignee.Id.ToString(), capturedPayloads[3]);
        Assert.DoesNotContain(assignee.Email!, capturedPayloads[3]);
    }

    [Fact]
    public async Task UserAndAssigneeMapping_GetPagedEndpoints_FilterPaginateAndOrderDeterministically()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "a-admin@example.com", AppRoles.Admin);
        var (a1, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "b-asg1@example.com", AppRoles.Assignee);
        var (a2, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "c-asg2@example.com", AppRoles.Assignee);
        var (_, sub) = await TestDbContextFactory.SeedCategoryAsync(db);

        db.AssigneeCategoryMappings.AddRange(
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = a1.Id, SubCategoryId = sub.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = a2.Id, SubCategoryId = sub.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var userServices = new ServiceCollection();
        userServices.AddLogging();
        userServices.AddSingleton(db);
        await using var sp = userServices.BuildServiceProvider();

        var mappingService = new AssigneeMappingService(db, NullLogger<AssigneeMappingService>.Instance);
        var mapPage1 = await mappingService.GetMappingsAsync(new AssigneeMappingQueryParametersDto { Page = 1, PageSize = 1 });
        Assert.Equal(2, mapPage1.TotalCount);
        Assert.Equal(2, mapPage1.TotalPages);
        Assert.Single(mapPage1.Items);

        var mapPage2 = await mappingService.GetMappingsAsync(new AssigneeMappingQueryParametersDto { Page = 2, PageSize = 1 });
        Assert.Single(mapPage2.Items);
        Assert.NotEqual(mapPage1.Items[0].Id, mapPage2.Items[0].Id);

        var mapFiltered = await mappingService.GetMappingsAsync(new AssigneeMappingQueryParametersDto { AssigneeId = a2.Id });
        Assert.Equal(1, mapFiltered.TotalCount);
        Assert.Equal(a2.Id, mapFiltered.Items[0].AssigneeId);
    }

    [Fact]
    public async Task UserManagement_GetUsersAsync_AndPostCommitCancellationSafety()
    {
        var dbName = $"HelpDeskUserPaginate_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<HelpDeskDbContext>(o =>
            o.UseInMemoryDatabase(dbName)
             .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<HelpDeskDbContext>()
            .AddDefaultTokenProviders();

        await using var sp = services.BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await TestDbContextFactory.SeedUserWithRoleAsync(db, "alpha@example.com", AppRoles.Admin);
        await TestDbContextFactory.SeedUserWithRoleAsync(db, "beta@example.com", AppRoles.Assignee);
        await TestDbContextFactory.SeedUserWithRoleAsync(db, "gamma@example.com", AppRoles.Requester, isActive: false);

        using var cts = new CancellationTokenSource();
        CancellationToken? capturedEmailToken = null;
        var emailMock = new Mock<IEmailService>();
        emailMock
            .Setup(e => e.SendAccountCreatedEmailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, CancellationToken>((_, ct) => capturedEmailToken = ct)
            .Returns(Task.CompletedTask);

        var userMgmt = new UserManagementService(
            db,
            userManager,
            new NotificationService(db, NullLogger<NotificationService>.Instance),
            emailMock.Object,
            new AuditService(db, new Microsoft.AspNetCore.Http.HttpContextAccessor()),
            NullLogger<UserManagementService>.Instance);

        // Pagination + Role filter
        var page1 = await userMgmt.GetUsersAsync(new UserQueryParametersDto { Page = 1, PageSize = 2 });
        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(2, page1.TotalPages);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal("alpha@example.com", page1.Items[0].Email);

        var inactiveOnly = await userMgmt.GetUsersAsync(new UserQueryParametersDto { IsActive = false });
        Assert.Equal(1, inactiveOnly.TotalCount);
        Assert.Equal("gamma@example.com", inactiveOnly.Items[0].Email);

        // Verify post-commit email dispatch passes CancellationToken.None
        var created = await userMgmt.CreateUserAsync(new CreateUserRequestDto
        {
            Email = "delta@example.com",
            FirstName = "Delta",
            LastName = "User",
            TemporaryPassword = "Strong!Password1",
            Roles = [AppRoles.Requester]
        }, cts.Token);

        Assert.True(created.Succeeded);
        Assert.Equal(CancellationToken.None, capturedEmailToken);
    }
}
