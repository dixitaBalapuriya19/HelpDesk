using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Http;

namespace HelpDesk.API.Services;

/// <summary>
/// Stages audit entries for the current request's actor, taken from the authenticated user's claims.
/// </summary>
public sealed class AuditService : IAuditService
{
    private const int MaxSummaryLength = 1000;
    private const int MaxLabelLength = 256;

    private readonly HelpDeskDbContext _dbContext;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public AuditService(HelpDeskDbContext dbContext, IHttpContextAccessor httpContextAccessor)
    {
        _dbContext = dbContext;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <inheritdoc />
    public void Record(string area, string action, string targetId, string? targetLabel, string summary)
    {
        var httpContext = _httpContextAccessor.HttpContext;
        var principal = httpContext?.User;

        var actorIdValue = principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                           ?? principal?.FindFirst("sub")?.Value;
        Guid? actorUserId = Guid.TryParse(actorIdValue, out var parsed) ? parsed : null;

        var actorEmail = principal?.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value
                         ?? principal?.FindFirst("email")?.Value
                         ?? "system";

        _dbContext.AuditEntries.Add(new AuditEntry
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = DateTimeOffset.UtcNow,
            ActorUserId = actorUserId,
            ActorEmail = Truncate(actorEmail, 256),
            Area = Truncate(area, 50),
            Action = Truncate(action, 50),
            TargetId = Truncate(targetId, 100),
            TargetLabel = targetLabel is null ? null : Truncate(targetLabel, MaxLabelLength),
            Summary = Truncate(summary, MaxSummaryLength),
            IpAddress = httpContext?.Connection.RemoteIpAddress?.ToString()
        });
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];
}
