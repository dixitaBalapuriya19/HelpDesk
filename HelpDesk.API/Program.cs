using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using FluentValidation;
using HelpDesk.API.Constants;
using HelpDesk.API.Controllers;
using HelpDesk.API.Data;
using HelpDesk.API.Filters;
using HelpDesk.API.Models;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Background;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.API.Services.Knowledge;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args); // use to configure our app before it starts

// Add services to the container.

builder.Services.AddDbContext<HelpDeskDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;

        options.Password.RequiredLength = 8;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = true;

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.AllowedForNewUsers = true;
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<HelpDeskDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

// Password reset links are valid for 30 minutes only. The token is also single-use: resetting the
// password rotates the security stamp, which invalidates every outstanding reset token.
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
{
    options.TokenLifespan = TimeSpan.FromMinutes(30);
});

builder.Services
    .AddOptions<JwtOptions>()
    .BindConfiguration(JwtOptions.SectionName)
    .Validate(options => options.TryValidate(out _), "Invalid JWT configuration.")
    .ValidateOnStart();

builder.Services
    .AddOptions<BootstrapAdminOptions>()
    .BindConfiguration(BootstrapAdminOptions.SectionName);

builder.Services
    .AddOptions<AttachmentStorageOptions>()
    .BindConfiguration(AttachmentStorageOptions.SectionName)
    .Configure<IConfiguration>((options, config) =>
    {
        var quotasSection = config.GetSection(AttachmentStorageOptions.QuotasSectionName);
        if (quotasSection.GetValue<int?>(nameof(AttachmentStorageOptions.MaxFilesPerTicket)) is { } maxFiles)
        {
            options.MaxFilesPerTicket = maxFiles;
        }
        if (quotasSection.GetValue<long?>(nameof(AttachmentStorageOptions.MaxTotalBytesPerTicket)) is { } maxTotal)
        {
            options.MaxTotalBytesPerTicket = maxTotal;
        }
        if (quotasSection.GetValue<long?>(nameof(AttachmentStorageOptions.MaxFileBytes)) is { } maxFile)
        {
            options.MaxFileSizeBytes = maxFile;
        }
    })
    .Validate(
        options => options.TryValidate(builder.Environment.ContentRootPath, out _),
        "Invalid attachment storage or quota configuration.")
    .ValidateOnStart();

builder.Services
    .AddOptions<EmailOptions>()
    .BindConfiguration(EmailOptions.SectionName)
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();

builder.Services
    .AddOptions<AiOptions>()
    .BindConfiguration(AiOptions.SectionName)
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<AiOptions>, AiOptionsValidator>();

var attachmentStorageOptions = builder.Configuration
    .GetSection(AttachmentStorageOptions.SectionName)
    .Get<AttachmentStorageOptions>() ?? new AttachmentStorageOptions();

if (builder.Configuration.GetValue<long?>($"{AttachmentStorageOptions.QuotasSectionName}:{nameof(AttachmentStorageOptions.MaxFileBytes)}") is { } configuredMaxFileBytes)
{
    attachmentStorageOptions.MaxFileSizeBytes = configuredMaxFileBytes;
}

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit =
        attachmentStorageOptions.MaxFileSizeBytes +
        AttachmentStorageOptions.MultipartEnvelopeOverheadBytes;
});

builder.Services.AddScoped<AttachmentUploadRequestLimitFilter>();

builder.Services.AddScoped<IdentitySeeder>();
builder.Services.AddScoped<CatalogSeeder>();
builder.Services.AddSingleton<ITokenService, JwtTokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IUserManagementService, UserManagementService>();
builder.Services.AddScoped<ITicketService, TicketService>();
builder.Services.AddScoped<ITicketStatusService, TicketStatusService>();
builder.Services.AddScoped<ITicketActionService, TicketActionService>();
builder.Services.AddScoped<ITicketPriorityService, TicketPriorityService>();
builder.Services.AddScoped<ITicketCommentService, TicketCommentService>();
builder.Services.AddScoped<ITicketAttachmentService, TicketAttachmentService>();
builder.Services.AddScoped<IApprovalService, ApprovalService>();
builder.Services.AddScoped<IReimbursementService, ReimbursementService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<ISystemSettingsService, SystemSettingsService>();
builder.Services.AddScoped<ITicketAssignmentService, TicketAssignmentService>();
builder.Services.AddScoped<IAssigneeMappingService, AssigneeMappingService>();
builder.Services.AddScoped<IAssigneeAvailabilityService, AssigneeAvailabilityService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddTransient<ISmtpEmailSender, MailKitSmtpEmailSender>();
builder.Services.AddSingleton<EmailOutboxSignal>();
builder.Services.AddSingleton<IEmailOutboxSignal>(sp => sp.GetRequiredService<EmailOutboxSignal>());
builder.Services.AddScoped<EmailOutboxProcessor>();
builder.Services.AddHostedService<EmailOutboxHostedService>();
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IPasswordResetMailer, PasswordResetMailer>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IAuditLogQueryService, AuditLogQueryService>();
// Checked at startup so a bad or missing public URL stops the API before any reset email is built.
// Required when Email:Enabled is true; an empty value is allowed when email is disabled.
builder.Services
    .AddOptions<PublicAppOptions>()
    .BindConfiguration(PublicAppOptions.SectionName)
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<PublicAppOptions>, PublicAppOptionsValidator>();
builder.Services.AddScoped<IEmailLogService, EmailLogService>();
builder.Services.AddHttpClient<IAiProvider, OpenAiCompatibleAiProvider>(client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
});
builder.Services.AddScoped<IAiTicketService, AiTicketService>();
builder.Services.AddSingleton<AiPriorityRecommendationQueue>();
builder.Services.AddSingleton<IAiPriorityRecommendationQueue>(sp => sp.GetRequiredService<AiPriorityRecommendationQueue>());
builder.Services.AddScoped<AiPriorityWorkProcessor>();
builder.Services.AddHostedService<AiPriorityRecommendationHostedService>();
builder.Services.AddOptions<TicketReminderOptions>()
    .BindConfiguration(TicketReminderOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddScoped<TicketReminderProcessor>();
builder.Services.AddHostedService<TicketReminderHostedService>();
builder.Services.AddSingleton<IKnowledgeRetrievalService, HelpDeskKnowledgeRetrievalService>();
builder.Services.AddScoped<IKnowledgeAssistantService, KnowledgeAssistantService>();
builder.Services.AddScoped<IAssignmentRecommendationService, AssignmentRecommendationService>();
builder.Services.AddScoped<IAdminReportService, AdminReportService>();

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
var signingKeyBytes = jwtOptions.ValidateAndDecodeKey();
var signingKey = new SymmetricSecurityKey(signingKeyBytes);

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userIdValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier)
                                  ?? context.Principal?.FindFirstValue("sub");
                var tokenSecurityStamp = context.Principal?.FindFirstValue(CustomClaimTypes.SecurityStamp);

                if (!Guid.TryParse(userIdValue, out var userId) ||
                    userId == Guid.Empty ||
                    string.IsNullOrWhiteSpace(tokenSecurityStamp))
                {
                    context.Fail("Invalid authentication token claims.");
                    return;
                }

                var dbContext = context.HttpContext.RequestServices.GetRequiredService<HelpDeskDbContext>();
                var userState = await dbContext.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new { u.IsActive, u.SecurityStamp, u.MustChangePassword })
                    .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

                if (userState is null ||
                    !userState.IsActive ||
                    string.IsNullOrWhiteSpace(userState.SecurityStamp) ||
                    !CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(userState.SecurityStamp),
                        Encoding.UTF8.GetBytes(tokenSecurityStamp)))
                {
                    context.Fail("User account is inactive or token is no longer valid.");
                    return;
                }

                // Per-session logout: a token whose jti was explicitly revoked is rejected,
                // while the user's other sessions (other jti values) remain valid.
                var tokenIdValue = context.Principal?.FindFirstValue("jti");
                if (Guid.TryParse(tokenIdValue, out var tokenId) &&
                    await dbContext.RevokedTokens
                        .AsNoTracking()
                        .AnyAsync(t => t.TokenId == tokenId, context.HttpContext.RequestAborted))
                {
                    context.Fail("This session has been signed out.");
                    return;
                }

                // Lets the middleware below block every endpoint except password change until the
                // user has chosen a new password. Read from the database on each request so it
                // takes effect immediately.
                if (userState.MustChangePassword && context.Principal?.Identity is ClaimsIdentity identity)
                {
                    identity.AddClaim(new Claim(CustomClaimTypes.MustChangePassword, "true"));
                }
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AuthorizationPolicies.AdminOnly, policy =>
        policy.RequireRole(AppRoles.Admin));
});

const string DefaultCorsPolicy = "HelpDeskCorsPolicy";
var allowedCorsOrigins = (builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
    .Where(origin => !string.IsNullOrWhiteSpace(origin) && !origin.Contains('*', StringComparison.Ordinal))
    .Select(origin => origin.Trim().TrimEnd('/'))
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy(DefaultCorsPolicy, policy =>
    {
        if (allowedCorsOrigins.Length > 0)
        {
            policy.WithOrigins(allowedCorsOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
    });
});

var reverseProxyOptions = builder.Configuration
    .GetSection(ReverseProxyOptions.SectionName)
    .Get<ReverseProxyOptions>() ?? new ReverseProxyOptions();
reverseProxyOptions.Validate();

builder.Services
    .AddOptions<ReverseProxyOptions>()
    .BindConfiguration(ReverseProxyOptions.SectionName);

if (reverseProxyOptions.Enabled)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = Math.Max(1, reverseProxyOptions.ForwardLimit);

        // Preserve default loopback KnownProxies/KnownIPNetworks and add only explicitly configured trusted proxies.
        foreach (var proxy in reverseProxyOptions.KnownProxies.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            options.KnownProxies.Add(IPAddress.Parse(proxy.Trim()));
        }

        foreach (var network in reverseProxyOptions.KnownNetworks.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network.Trim()));
        }
    });
}

builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(Math.Max(1, reverseProxyOptions.HstsMaxAgeDays));
});

// Production deployments behind a reverse proxy must configure ForwardedHeadersOptions with explicit
// KnownProxies / KnownIPNetworks before UseRateLimiter() so RemoteIpAddress reflects the client IP.
var loginPermitLimit = Math.Max(1, builder.Configuration.GetValue<int?>("AuthRateLimiting:LoginPermitLimit") ?? 10);
var loginWindowSeconds = Math.Max(1, builder.Configuration.GetValue<int?>("AuthRateLimiting:WindowSeconds") ?? 60);

var globalPermitLimit = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:GlobalPermitLimit") ?? 120);
var globalWindowSeconds = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:GlobalWindowSeconds") ?? 60);

var aiPermitLimit = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:AiPermitLimit") ?? 10);
var aiWindowSeconds = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:AiWindowSeconds") ?? 60);

var uploadPermitLimit = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:UploadPermitLimit") ?? 20);
var uploadWindowSeconds = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:UploadWindowSeconds") ?? 60);

var writePermitLimit = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:WritePermitLimit") ?? 30);
var writeWindowSeconds = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:WriteWindowSeconds") ?? 60);

var reportsPermitLimit = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:ReportsPermitLimit") ?? 20);
var reportsWindowSeconds = Math.Max(1, builder.Configuration.GetValue<int?>("RateLimiting:ReportsWindowSeconds") ?? 60);

static string GetIpPartitionKey(HttpContext httpContext)
{
    var ip = httpContext.Connection.RemoteIpAddress?.ToString();
    return string.IsNullOrWhiteSpace(ip) ? "ip:unknown" : $"ip:{ip}";
}

static string GetUserOrIpPartitionKey(HttpContext httpContext)
{
    if (httpContext.User?.Identity?.IsAuthenticated == true)
    {
        var userId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                     ?? httpContext.User.FindFirstValue("sub");
        if (!string.IsNullOrWhiteSpace(userId))
        {
            return $"user:{userId}";
        }
    }

    return GetIpPartitionKey(httpContext);
}

static FixedWindowRateLimiterOptions BuildFixedWindowOptions(int permitLimit, int windowSeconds) => new()
{
    PermitLimit = permitLimit,
    Window = TimeSpan.FromSeconds(windowSeconds),
    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    QueueLimit = 0,
    AutoReplenishment = true
};

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }

        var message = context.HttpContext.Request.Path.StartsWithSegments("/api/auth/login", StringComparison.OrdinalIgnoreCase)
            ? "Too many login attempts. Please try again later."
            : "Too many requests. Please try again later.";

        await context.HttpContext.Response.WriteAsJsonAsync(new { message }, cancellationToken);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetUserOrIpPartitionKey(httpContext),
            factory: _ => BuildFixedWindowOptions(globalPermitLimit, globalWindowSeconds)));

    options.AddPolicy(RateLimitingPolicies.Login, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetIpPartitionKey(httpContext),
            factory: _ => BuildFixedWindowOptions(loginPermitLimit, loginWindowSeconds)));

    options.AddPolicy(RateLimitingPolicies.Ai, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetUserOrIpPartitionKey(httpContext),
            factory: _ => BuildFixedWindowOptions(aiPermitLimit, aiWindowSeconds)));

    options.AddPolicy(RateLimitingPolicies.Upload, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetUserOrIpPartitionKey(httpContext),
            factory: _ => BuildFixedWindowOptions(uploadPermitLimit, uploadWindowSeconds)));

    options.AddPolicy(RateLimitingPolicies.Write, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetUserOrIpPartitionKey(httpContext),
            factory: _ => BuildFixedWindowOptions(writePermitLimit, writeWindowSeconds)));

    options.AddPolicy(RateLimitingPolicies.AiWrite, httpContext =>
        RateLimitPartition.Get(
            partitionKey: GetUserOrIpPartitionKey(httpContext),
            factory: _ => RateLimiter.CreateChained(
                new FixedWindowRateLimiter(BuildFixedWindowOptions(writePermitLimit, writeWindowSeconds)),
                new FixedWindowRateLimiter(BuildFixedWindowOptions(aiPermitLimit, aiWindowSeconds)))));

    options.AddPolicy(RateLimitingPolicies.Reports, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetUserOrIpPartitionKey(httpContext),
            factory: _ => BuildFixedWindowOptions(reportsPermitLimit, reportsWindowSeconds)));
});

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.AddScoped<FluentValidationActionFilter>();
builder.Services.AddControllers(options =>
{
    options.Filters.Add<FluentValidationActionFilter>();
}); // application will use controllers to handle HTTP requests.
builder.Services.AddEndpointsApiExplorer(); // This registers the API endpoint discovery service.
builder.Services.AddSwaggerGen(options => // This enables Swagger/OpenAPI documentation
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter your JWT Bearer token."
    });

    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

var app = builder.Build();

// Seed roles/admin/catalog at startup. On shared hosting the app is stopped when idle and the
// database may be slow or briefly unreachable when it starts again; an unhandled failure here used
// to crash startup and leave the site down (HTTP 500.30) until a manual restart. So: retry with
// backoff, and if the database still is not ready, log it and start anyway (seeding is idempotent
// and production data is already seeded; /api/health reports the database state).
{
    var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("HelpDesk.Startup");
    var seedDelays = new[] { 2, 4, 8 }.Select(s => TimeSpan.FromSeconds(s)).ToArray();

    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await using var scope = app.Services.CreateAsyncScope();

            var seeder = scope.ServiceProvider.GetRequiredService<IdentitySeeder>();
            await seeder.SeedAsync(app.Lifetime.ApplicationStopping);

            var catalogSeeder = scope.ServiceProvider.GetRequiredService<CatalogSeeder>();
            await catalogSeeder.SeedAsync(app.Lifetime.ApplicationStopping);
            break;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && attempt <= seedDelays.Length)
        {
            startupLogger.LogWarning(
                "Startup seeding attempt {Attempt} failed with {ExceptionType}: {Message}. Retrying in {Delay}s.",
                attempt, ex.GetType().Name, ex.Message, seedDelays[attempt - 1].TotalSeconds);
            await Task.Delay(seedDelays[attempt - 1], app.Lifetime.ApplicationStopping);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            startupLogger.LogError(
                "Startup seeding failed after {Attempts} attempts with {ExceptionType}: {Message}. Starting without seeding.",
                attempt, ex.GetType().Name, ex.Message);
            break;
        }
    }
}

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exceptionFeature = context.Features.Get<IExceptionHandlerFeature>();
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("HelpDesk.GlobalExceptionHandler");

        if (exceptionFeature?.Error is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return;
        }

        if (exceptionFeature?.Error is not null)
        {
            logger.LogError(
                "Unhandled {ExceptionType} while processing {Method} {Path} (TraceId={TraceId}).",
                exceptionFeature.Error.GetType().Name,
                context.Request.Method,
                context.Request.Path.Value,
                context.TraceIdentifier);
        }

        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            message = "An unexpected error occurred.",
            traceId = context.TraceIdentifier
        });
    });
});

// Configure the HTTP request pipeline.
if (reverseProxyOptions.Enabled)
{
    app.UseForwardedHeaders();
}

if (app.Environment.IsDevelopment()) //checks if application
{
    app.UseSwagger();//exposes the generated OpenAPI JSON document.
    app.UseSwaggerUI();//provides the interactive browser interface.
}
else
{
    if (reverseProxyOptions.EnableHsts)
    {
        app.UseHsts();
    }

    app.UseHttpsRedirection();
}

app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers.TryAdd("X-Content-Type-Options", "nosniff");
        headers.TryAdd("X-Frame-Options", "DENY");
        headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
        headers.TryAdd("X-Permitted-Cross-Domain-Policies", "none");
        headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=()");

        // Content-Security-Policy for API responses (JSON only). Swagger UI needs inline scripts,
        // so it is excluded; it is only enabled in Development.
        if (!context.Request.Path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase))
        {
            headers.TryAdd("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'; base-uri 'none'");
        }

        if (context.Request.Path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase))
        {
            headers["Cache-Control"] = "no-store";
            headers["Pragma"] = "no-cache";
        }

        return Task.CompletedTask;
    });

    await next();
});

app.UseCors(DefaultCorsPolicy);

app.UseAuthentication();

// A user with a temporary password may only change it (plus read their profile and sign out)
// until the flag is cleared. Everything else returns 403 with a stable error code.
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        context.User.HasClaim(CustomClaimTypes.MustChangePassword, "true") &&
        !PasswordChangeRules.IsExemptPath(context.Request.Path))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(
            """{"code":"PASSWORD_CHANGE_REQUIRED","message":"You must change your temporary password before continuing."}""");
        return;
    }

    await next();
});

app.UseRateLimiter();
app.UseAuthorization();//Authorization determines whether a user is permitted to access a particular resource.

app.MapHealthChecks("/health");
// Also under /api so it is reachable through the Vercel "/api/*" rewrite for diagnostics.
app.MapHealthChecks("/api/health");
app.MapControllers();//This connects our controllers and their route definitions to the application's request-handling system.

app.Run();

public partial class Program { }
