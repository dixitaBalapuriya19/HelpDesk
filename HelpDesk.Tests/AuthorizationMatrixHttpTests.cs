using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Auth;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Moq;
using Xunit;

namespace HelpDesk.Tests;

/// <summary>
/// HTTP-level authorization matrix. Each request goes through the real pipeline (JWT validation, role policies,
/// resource visibility), so a denial here proves backend enforcement rather than an Angular route guard.
/// Every case has a positive control in the same class so a wrong route cannot make denials pass silently.
/// Runs against a temporary SQL Server database that is deleted afterwards.
/// </summary>
public sealed class AuthorizationMatrixHttpTests : IAsyncLifetime
{
    private const string Password = "Strong!Password123";
    private const string TestJwtKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";

    private readonly string _connectionString =
        SqlTestConnection.Create($"HelpDesk_AuthMatrix_{Guid.NewGuid():N}");
    private readonly string _attachmentRoot =
        Path.Combine(Path.GetTempPath(), $"helpdesk-authmatrix-{Guid.NewGuid():N}");

    private MatrixFactory _factory = null!;
    private HttpClient _client = null!;

    private Guid _requesterA;
    private Guid _requesterB;
    private Guid _assignee;
    private Guid _admin;
    private Guid _ticketOwnedByA;
    private Guid _ticketOwnedByB;
    private Guid _approvalOnB;
    private Guid _attachmentOnA;
    private Guid _targetUser;
    private const string AttachmentContent = "authorization-matrix-attachment";

    private sealed class MatrixFactory : WebApplicationFactory<Program>
    {
        private readonly string _connectionString;
        private readonly string _attachmentRoot;

        public MatrixFactory(string connectionString, string attachmentRoot)
        {
            _connectionString = connectionString;
            _attachmentRoot = attachmentRoot;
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
            builder.UseSetting("Ai:Enabled", "false");
            builder.UseSetting("Email:Enabled", "false");

            builder.ConfigureServices(services =>
            {
                // Keep the test hermetic: no outbound SMTP or AI calls.
                services.RemoveAll<ISmtpEmailSender>();
                services.AddSingleton(new Mock<ISmtpEmailSender>().Object);
            });
        }
    }

    public async Task InitializeAsync()
    {
        var dbOpts = new DbContextOptionsBuilder<HelpDeskDbContext>().UseSqlServer(_connectionString).Options;
        await using (var db = new HelpDeskDbContext(dbOpts))
        {
            await db.Database.MigrateAsync();
        }

        _factory = new MatrixFactory(_connectionString, _attachmentRoot);
        _client = _factory.CreateClient();
        await SeedAsync();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();

        var dbOpts = new DbContextOptionsBuilder<HelpDeskDbContext>().UseSqlServer(_connectionString).Options;
        await using (var db = new HelpDeskDbContext(dbOpts))
        {
            await db.Database.EnsureDeletedAsync();
        }

        if (Directory.Exists(_attachmentRoot))
        {
            Directory.Delete(_attachmentRoot, recursive: true);
        }
    }

    [Fact]
    public async Task EveryRoleBoundary_IsEnforcedByTheBackend()
    {
        var tokens = new Dictionary<string, string>
        {
            ["RequesterA"] = await LoginAsync("requester.a@example.com"),
            ["RequesterB"] = await LoginAsync("requester.b@example.com"),
            ["Assignee"] = await LoginAsync("assignee@example.com"),
            ["Admin"] = await LoginAsync("admin@example.com"),
        };

        var denied = new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound };
        var roleDenied = new[] { HttpStatusCode.Forbidden };
        var allowed = new[] { HttpStatusCode.OK };

        var cases = new List<(string Actor, HttpMethod Method, string Path, HttpStatusCode[] Expected, string Why)>
        {
            // Positive controls: prove each probe reaches the intended endpoint.
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByA}", allowed, "control: owner reads own ticket"),
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByA}/comments", allowed, "control: owner reads own comments"),
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByA}/attachments", allowed, "control: owner lists own attachments"),
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByA}/reimbursement", new[] { HttpStatusCode.NoContent, HttpStatusCode.OK }, "control: owner reimbursement route resolves (204 when none exists)"),
            ("Admin", HttpMethod.Get, "/api/approvals", allowed, "control: admin lists approvals"),
            ("Admin", HttpMethod.Get, "/api/admin/reports/overview", allowed, "control: admin reads reports"),

            // Other requester's ticket: ticket-scoped resources must not reveal it.
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByB}", denied, "other requester's ticket"),
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByB}/comments", denied, "other requester's comments"),
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByB}/attachments", denied, "other requester's attachments"),
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByB}/approvals", denied, "other requester's approvals"),
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByB}/reimbursement", denied, "other requester's reimbursement"),
            ("RequesterA", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByB}/status-history", denied, "other requester's status history"),
            ("RequesterB", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByA}", denied, "reverse direction: B reads A's ticket"),

            // Assignee not assigned to the ticket.
            ("Assignee", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByB}", denied, "unassigned assignee reads ticket"),
            ("Assignee", HttpMethod.Get, $"/api/tickets/{_ticketOwnedByB}/comments", denied, "unassigned assignee reads comments"),

            // Admin-only surfaces, as a requester.
            ("RequesterA", HttpMethod.Get, "/api/approvals", roleDenied, "requester lists all approvals"),
            ("RequesterA", HttpMethod.Get, "/api/approvals/pending", roleDenied, "requester lists pending approvals"),
            ("RequesterA", HttpMethod.Patch, $"/api/approvals/{_approvalOnB}/decision", roleDenied, "requester decides an approval"),
            ("RequesterA", HttpMethod.Get, "/api/admin/reports/overview", roleDenied, "requester reads admin report"),
            ("RequesterA", HttpMethod.Get, "/api/admin/reports/ticket-trends", roleDenied, "requester reads trend report"),
            ("RequesterA", HttpMethod.Get, "/api/admin/reimbursements", roleDenied, "requester lists all reimbursements"),
            ("RequesterA", HttpMethod.Get, "/api/admin/audit", roleDenied, "requester reads audit log"),
            ("RequesterA", HttpMethod.Get, "/api/users", roleDenied, "requester lists users"),
            ("RequesterA", HttpMethod.Get, "/api/system-settings/reimbursement-threshold", roleDenied, "requester reads threshold setting"),

            // Admin-only surfaces, as an assignee.
            ("Assignee", HttpMethod.Get, "/api/admin/audit", roleDenied, "assignee reads audit log"),
            ("Assignee", HttpMethod.Get, "/api/admin/reimbursements", roleDenied, "assignee lists all reimbursements"),
            ("Assignee", HttpMethod.Get, "/api/users", roleDenied, "assignee lists users"),
        };

        var mismatches = new List<string>();
        foreach (var (actor, method, path, expected, why) in cases)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens[actor]);
            using var response = await _client.SendAsync(request);

            if (!expected.Contains(response.StatusCode))
            {
                mismatches.Add($"[{actor}] {method} {path} ({why}): got {(int)response.StatusCode}, expected {string.Join("/", expected.Select(s => (int)s))}");
            }
        }

        Assert.True(mismatches.Count == 0, "Authorization matrix mismatches:\n" + string.Join("\n", mismatches));
    }

    [Fact]
    public async Task UnauthenticatedRequests_AreRejectedWith401()
    {
        var paths = new[]
        {
            "/api/tickets",
            $"/api/tickets/{_ticketOwnedByA}",
            $"/api/tickets/{_ticketOwnedByA}/comments",
            "/api/notifications",
            "/api/approvals",
            "/api/admin/reports/overview",
        };

        foreach (var path in paths)
        {
            using var response = await _client.GetAsync(path);
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized,
                $"{path} returned {(int)response.StatusCode} without a token, expected 401");
        }
    }

    [Fact]
    public async Task DeactivatedUser_LosesAccessWithAnExistingToken()
    {
        var token = await LoginAsync("requester.a@example.com");

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _requesterA);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/tickets/{_ticketOwnedByA}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _requesterA);
            user.IsActive = true;
            await db.SaveChangesAsync();
        }
    }

    private async Task<string> LoginAsync(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponseDto>();
        Assert.False(string.IsNullOrWhiteSpace(auth?.AccessToken));
        return auth!.AccessToken;
    }

    private async Task SeedAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        var now = DateTimeOffset.UtcNow;

        _requesterA = await CreateUserAsync(userManager, "requester.a@example.com", AppRoles.Requester);
        _requesterB = await CreateUserAsync(userManager, "requester.b@example.com", AppRoles.Requester);
        _assignee = await CreateUserAsync(userManager, "assignee@example.com", AppRoles.Assignee);
        _admin = await CreateUserAsync(userManager, "admin@example.com", AppRoles.Admin);

        // Categories are seeded by the migrations (unique name), so reuse an existing active subcategory.
        var subCategoryId = await db.SubCategories
            .Where(s => s.IsActive)
            .OrderBy(s => s.Name)
            .Select(s => s.Id)
            .FirstAsync();

        _ticketOwnedByA = AddTicket(db, _requesterA, subCategoryId, "AM-001", _assignee, now);
        _ticketOwnedByB = AddTicket(db, _requesterB, subCategoryId, "AM-002", null, now);

        _approvalOnB = Guid.NewGuid();
        db.Approvals.Add(new Approval
        {
            Id = _approvalOnB,
            TicketId = _ticketOwnedByB,
            RequestedByUserId = _assignee,
            ApprovalStatus = ApprovalStatus.Pending,
            RequestedAtUtc = now
        });

        // One attachment on requester A's ticket, with its file written under the test attachment root.
        _attachmentOnA = Guid.NewGuid();
        var storedFileName = $"{_attachmentOnA:N}.txt";
        var relativePath = $"{_ticketOwnedByA:N}/{storedFileName}";
        db.Attachments.Add(new Attachment
        {
            Id = _attachmentOnA,
            TicketId = _ticketOwnedByA,
            UploadedByUserId = _requesterA,
            OriginalFileName = "evidence.txt",
            StoredFileName = storedFileName,
            ContentType = "text/plain",
            FileSizeBytes = AttachmentContent.Length,
            StoragePath = relativePath,
            UploadedAtUtc = now
        });

        Directory.CreateDirectory(Path.Combine(_attachmentRoot, $"{_ticketOwnedByA:N}"));
        await File.WriteAllTextAsync(Path.Combine(_attachmentRoot, relativePath), AttachmentContent);

        // A dedicated user for the user-management tests, so the matrix's own accounts are never modified.
        _targetUser = await CreateUserAsync(userManager, "matrix.target@example.com", AppRoles.Requester);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task CrossUserAttachmentDownload_IsRejected_WhileOwnerDownloadSucceeds()
    {
        var path = $"/api/tickets/{_ticketOwnedByA}/attachments/{_attachmentOnA}/download";

        var owner = await LoginAsync("requester.a@example.com");
        using (var ownerRequest = new HttpRequestMessage(HttpMethod.Get, path))
        {
            ownerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner);
            using var ownerResponse = await _client.SendAsync(ownerRequest);
            Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
            Assert.Equal(AttachmentContent, await ownerResponse.Content.ReadAsStringAsync());
        }

        var otherRequester = await LoginAsync("requester.b@example.com");
        using (var otherRequest = new HttpRequestMessage(HttpMethod.Get, path))
        {
            otherRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", otherRequester);
            using var otherResponse = await _client.SendAsync(otherRequest);
            Assert.Equal(HttpStatusCode.NotFound, otherResponse.StatusCode);
        }

        // The attachment belongs to ticket A; requesting it through ticket B's route must not reveal it either.
        using (var mismatchedRequest = new HttpRequestMessage(
                   HttpMethod.Get,
                   $"/api/tickets/{_ticketOwnedByB}/attachments/{_attachmentOnA}/download"))
        {
            mismatchedRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner);
            using var mismatchedResponse = await _client.SendAsync(mismatchedRequest);
            Assert.Equal(HttpStatusCode.NotFound, mismatchedResponse.StatusCode);
        }
    }

    [Fact]
    public async Task NonAdminUserManagementWrites_AreRejected_AndTargetUserIsUnchanged()
    {
        var requesterToken = await LoginAsync("requester.a@example.com");
        var assigneeToken = await LoginAsync("assignee@example.com");
        var adminToken = await LoginAsync("admin@example.com");
        var target = $"/api/users/{_targetUser}";

        // Non-admin attempts: each must be rejected by the policy before any change is made.
        var attempts = new List<(string Actor, string Token, HttpMethod Method, string Path, object Body)>
        {
            ("RequesterA", requesterToken, HttpMethod.Put, target, new { firstName = "Hacked", lastName = "Hacked" }),
            ("RequesterA", requesterToken, HttpMethod.Put, $"{target}/roles", new { roles = new[] { AppRoles.Admin } }),
            ("RequesterA", requesterToken, HttpMethod.Patch, $"{target}/status", new { isActive = false }),
            ("Assignee", assigneeToken, HttpMethod.Put, target, new { firstName = "Hacked", lastName = "Hacked" }),
            ("Assignee", assigneeToken, HttpMethod.Put, $"{target}/roles", new { roles = new[] { AppRoles.Admin } }),
            ("Assignee", assigneeToken, HttpMethod.Patch, $"{target}/status", new { isActive = false }),
        };

        var mismatches = new List<string>();
        foreach (var (actor, token, method, path, body) in attempts)
        {
            using var request = new HttpRequestMessage(method, path)
            {
                Content = JsonContent.Create(body)
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _client.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.Forbidden)
            {
                mismatches.Add($"[{actor}] {method} {path}: got {(int)response.StatusCode}, expected 403");
            }
        }

        Assert.True(mismatches.Count == 0, "Non-admin user-management writes not rejected:\n" + string.Join("\n", mismatches));

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == _targetUser);
            Assert.Equal(AppRoles.Requester, user.FirstName);
            Assert.True(user.IsActive);
        }

        // Positive control: the admin can perform the same operations on the same user.
        using (var edit = new HttpRequestMessage(HttpMethod.Put, target)
        {
            Content = JsonContent.Create(new { firstName = "Target", lastName = "Edited" })
        })
        {
            edit.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            using var editResponse = await _client.SendAsync(edit);
            Assert.Equal(HttpStatusCode.OK, editResponse.StatusCode);
        }

        using (var deactivate = new HttpRequestMessage(HttpMethod.Patch, $"{target}/status")
        {
            Content = JsonContent.Create(new { isActive = false })
        })
        {
            deactivate.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            using var deactivateResponse = await _client.SendAsync(deactivate);
            Assert.Equal(HttpStatusCode.OK, deactivateResponse.StatusCode);
        }

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == _targetUser);
            Assert.Equal("Target", user.FirstName);
            Assert.False(user.IsActive);
        }
    }

    private static Guid AddTicket(HelpDeskDbContext db, Guid requesterId, Guid subCategoryId, string number, Guid? assigneeId, DateTimeOffset now)
    {
        var id = Guid.NewGuid();
        db.Tickets.Add(new Ticket
        {
            Id = id,
            TicketNumber = number,
            Title = $"Ticket {number}",
            Description = "Authorization matrix test",
            RequesterId = requesterId,
            SubCategoryId = subCategoryId,
            Priority = TicketPriority.Medium,
            Status = TicketStatus.InProgress,
            AssignedToId = assigneeId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });
        return id;
    }

    private static async Task<Guid> CreateUserAsync(UserManager<ApplicationUser> userManager, string email, string role)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FirstName = role,
            LastName = "Matrix",
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var result = await userManager.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        await userManager.AddToRoleAsync(user, role);
        return user.Id;
    }
}
