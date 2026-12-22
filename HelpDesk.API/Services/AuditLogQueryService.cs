using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Audit;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Returns filtered, paged audit log entries, newest first.
/// </summary>
public sealed class AuditLogQueryService : IAuditLogQueryService
{
    private readonly HelpDeskDbContext _dbContext;

    public AuditLogQueryService(HelpDeskDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<AuditLogPageDto> GetPageAsync(AuditLogQueryDto query, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var entries = _dbContext.AuditEntries.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Area))
        {
            var area = query.Area.Trim();
            entries = entries.Where(e => e.Area == area);
        }

        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var action = query.Action.Trim();
            entries = entries.Where(e => e.Action == action);
        }

        if (query.FromDate.HasValue)
        {
            var from = new DateTimeOffset(query.FromDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            entries = entries.Where(e => e.OccurredAtUtc >= from);
        }

        if (query.ToDate.HasValue)
        {
            // Inclusive end of day: strictly before the following midnight.
            var toExclusive = new DateTimeOffset(query.ToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            entries = entries.Where(e => e.OccurredAtUtc < toExclusive);
        }

        var total = await entries.CountAsync(cancellationToken);

        var items = await entries
            .OrderByDescending(e => e.OccurredAtUtc)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new AuditLogEntryDto
            {
                Id = e.Id,
                OccurredAtUtc = e.OccurredAtUtc,
                ActorUserId = e.ActorUserId,
                ActorEmail = e.ActorEmail,
                Area = e.Area,
                Action = e.Action,
                TargetId = e.TargetId,
                TargetLabel = e.TargetLabel,
                Summary = e.Summary,
                IpAddress = e.IpAddress
            })
            .ToListAsync(cancellationToken);

        return new AuditLogPageDto
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        };
    }
}
