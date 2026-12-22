using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Reimbursements;
using HelpDesk.API.DTOs.Reports;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements Admin-only, read-only SQL-aggregated reporting queries for HelpDesk operations.
/// </summary>
public sealed class AdminReportService : IAdminReportService
{
    /// <summary>Trend window used when the caller gives no date bounds.</summary>
    public const int DefaultTrendDays = 30;

    /// <summary>Upper bound on the number of daily points a single trend request may return.</summary>
    public const int MaxTrendDays = 366;

    private readonly HelpDeskDbContext _dbContext;

    public AdminReportService(HelpDeskDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AdminTicketOverviewReportDto>> GetTicketOverviewAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeDateRange(query, out var fromUtc, out var toUtc, out var validationError))
        {
            return TicketOperationResult<AdminTicketOverviewReportDto>.BadRequest(validationError!);
        }

        var accessError = await ValidateActiveAdminAsync<AdminTicketOverviewReportDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var baseQuery = ApplyTicketCreatedDateFilter(_dbContext.Tickets.AsNoTracking(), fromUtc, toUtc);

        var statusCounts = await baseQuery
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);

        var priorityCounts = await baseQuery
            .GroupBy(t => t.Priority)
            .Select(g => new { Priority = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Priority, x => x.Count, cancellationToken);

        var byStatus = Enum.GetValues<TicketStatus>()
            .Select(s => new TicketStatusCountDto
            {
                Status = s,
                Count = statusCounts.GetValueOrDefault(s, 0)
            })
            .ToList();

        var byPriority = Enum.GetValues<TicketPriority>()
            .Select(p => new TicketPriorityCountDto
            {
                Priority = p,
                Count = priorityCounts.GetValueOrDefault(p, 0)
            })
            .ToList();

        return TicketOperationResult<AdminTicketOverviewReportDto>.Success(new AdminTicketOverviewReportDto
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            TotalTickets = byStatus.Sum(x => x.Count),
            ByStatus = byStatus,
            ByPriority = byPriority
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<CategoryTicketReportDto>> GetCategoryReportAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeDateRange(query, out var fromUtc, out var toUtc, out var validationError))
        {
            return TicketOperationResult<CategoryTicketReportDto>.BadRequest(validationError!);
        }

        var accessError = await ValidateActiveAdminAsync<CategoryTicketReportDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var subCategories = await _dbContext.SubCategories
            .AsNoTracking()
            .Select(sc => new
            {
                sc.Id,
                sc.Name,
                sc.IsActive,
                sc.CategoryId,
                CategoryName = sc.Category.Name,
                CategoryIsActive = sc.Category.IsActive
            })
            .OrderBy(sc => sc.CategoryName)
            .ThenBy(sc => sc.Name)
            .ThenBy(sc => sc.Id)
            .ToListAsync(cancellationToken);

        var ticketCountsBySubCategory = await ApplyTicketCreatedDateFilter(_dbContext.Tickets.AsNoTracking(), fromUtc, toUtc)
            .GroupBy(t => t.SubCategoryId)
            .Select(g => new { SubCategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.SubCategoryId, x => x.Count, cancellationToken);

        var categories = subCategories
            .GroupBy(sc => new { sc.CategoryId, sc.CategoryName, sc.CategoryIsActive })
            .Select(g =>
            {
                var subItems = g.Select(sc => new SubCategoryTicketCountDto
                {
                    SubCategoryId = sc.Id,
                    SubCategoryName = sc.Name,
                    IsActive = sc.IsActive,
                    TicketCount = ticketCountsBySubCategory.GetValueOrDefault(sc.Id, 0)
                }).ToList();

                return new CategoryTicketCountGroupDto
                {
                    CategoryId = g.Key.CategoryId,
                    CategoryName = g.Key.CategoryName,
                    IsActive = g.Key.CategoryIsActive,
                    TotalTickets = subItems.Sum(s => s.TicketCount),
                    SubCategories = subItems
                };
            })
            .OrderBy(c => c.CategoryName)
            .ThenBy(c => c.CategoryId)
            .ToList();

        return TicketOperationResult<CategoryTicketReportDto>.Success(new CategoryTicketReportDto
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            Categories = categories
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AssignmentWorkloadReportDto>> GetAssignmentWorkloadReportAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeDateRange(query, out var fromUtc, out var toUtc, out var validationError))
        {
            return TicketOperationResult<AssignmentWorkloadReportDto>.BadRequest(validationError!);
        }

        var accessError = await ValidateActiveAdminAsync<AssignmentWorkloadReportDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var periodTickets = ApplyTicketCreatedDateFilter(_dbContext.Tickets.AsNoTracking(), fromUtc, toUtc);
        var assignedCount = await periodTickets.CountAsync(t => t.AssignedToId != null, cancellationToken);
        var unassignedCount = await periodTickets.CountAsync(t => t.AssignedToId == null, cancellationToken);

        var normalizedAssigneeRole = AppRoles.Assignee.ToUpperInvariant();
        var activeAssignees = await (
            from u in _dbContext.Users.AsNoTracking()
            join ur in _dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            join a in _dbContext.AssigneeAvailabilities.AsNoTracking() on u.Id equals a.AssigneeId into avGroup
            from av in avGroup.DefaultIfEmpty()
            where u.IsActive && r.NormalizedName == normalizedAssigneeRole
            select new
            {
                u.Id,
                Name = (u.FirstName + " " + u.LastName).Trim(),
                IsAvailable = av != null && av.IsAvailable
            }
        ).Distinct().ToListAsync(cancellationToken);

        // Open workload follows canonical rule: assigned tickets with Status != Resolved.
        var openWorkloads = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.AssignedToId.HasValue && t.Status != TicketStatus.Resolved)
            .GroupBy(t => t.AssignedToId!.Value)
            .Select(g => new { AssigneeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.AssigneeId, x => x.Count, cancellationToken);

        var periodCounts = await periodTickets
            .Where(t => t.AssignedToId.HasValue)
            .GroupBy(t => t.AssignedToId!.Value)
            .Select(g => new { AssigneeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.AssigneeId, x => x.Count, cancellationToken);

        var workloads = activeAssignees
            .Select(a => new AssigneeWorkloadItemDto
            {
                AssigneeId = a.Id,
                AssigneeName = a.Name,
                IsAvailable = a.IsAvailable,
                OpenWorkloadCount = openWorkloads.GetValueOrDefault(a.Id, 0),
                AssignedInPeriodCount = periodCounts.GetValueOrDefault(a.Id, 0)
            })
            .OrderByDescending(w => w.OpenWorkloadCount)
            .ThenBy(w => w.AssigneeName)
            .ThenBy(w => w.AssigneeId)
            .ToList();

        return TicketOperationResult<AssignmentWorkloadReportDto>.Success(new AssignmentWorkloadReportDto
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            TotalTickets = assignedCount + unassignedCount,
            AssignedTickets = assignedCount,
            UnassignedTickets = unassignedCount,
            AssigneeWorkloads = workloads
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ApprovalSummaryReportDto>> GetApprovalSummaryReportAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeDateRange(query, out var fromUtc, out var toUtc, out var validationError))
        {
            return TicketOperationResult<ApprovalSummaryReportDto>.BadRequest(validationError!);
        }

        var accessError = await ValidateActiveAdminAsync<ApprovalSummaryReportDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var approvalsQuery = _dbContext.Approvals.AsNoTracking();
        if (fromUtc.HasValue)
        {
            var from = fromUtc.Value;
            approvalsQuery = approvalsQuery.Where(a => a.RequestedAtUtc >= from);
        }

        if (toUtc.HasValue)
        {
            var to = toUtc.Value;
            approvalsQuery = approvalsQuery.Where(a => a.RequestedAtUtc <= to);
        }

        var counts = await approvalsQuery
            .GroupBy(a => a.ApprovalStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);

        var pending = counts.GetValueOrDefault(ApprovalStatus.Pending, 0);
        var approved = counts.GetValueOrDefault(ApprovalStatus.Approved, 0);
        var rejected = counts.GetValueOrDefault(ApprovalStatus.Rejected, 0);

        return TicketOperationResult<ApprovalSummaryReportDto>.Success(new ApprovalSummaryReportDto
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            TotalApprovals = pending + approved + rejected,
            PendingCount = pending,
            ApprovedCount = approved,
            RejectedCount = rejected
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ResolutionReportDto>> GetResolutionReportAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeDateRange(query, out var fromUtc, out var toUtc, out var validationError))
        {
            return TicketOperationResult<ResolutionReportDto>.BadRequest(validationError!);
        }

        var accessError = await ValidateActiveAdminAsync<ResolutionReportDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        var resolvedQuery = _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Status == TicketStatus.Resolved && t.ResolvedAtUtc.HasValue);

        if (fromUtc.HasValue)
        {
            var from = fromUtc.Value;
            resolvedQuery = resolvedQuery.Where(t => t.ResolvedAtUtc!.Value >= from);
        }

        if (toUtc.HasValue)
        {
            var to = toUtc.Value;
            resolvedQuery = resolvedQuery.Where(t => t.ResolvedAtUtc!.Value <= to);
        }

        var resolvedCount = await resolvedQuery.CountAsync(cancellationToken);
        double? avgHours = null;

        if (resolvedCount > 0)
        {
            var avgSeconds = await resolvedQuery
                .Select(t => (double?)EF.Functions.DateDiffSecond(t.CreatedAtUtc, t.ResolvedAtUtc!.Value))
                .AverageAsync(cancellationToken);

            if (avgSeconds.HasValue)
            {
                avgHours = Math.Round(Math.Max(0d, avgSeconds.Value) / 3600.0, 2, MidpointRounding.AwayFromZero);
            }
        }

        return TicketOperationResult<ResolutionReportDto>.Success(new ResolutionReportDto
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            ResolvedTicketsCount = resolvedCount,
            AverageResolutionHours = avgHours
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketTrendReportDto>> GetTicketTrendsAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeDateRange(query, out var requestedFrom, out var requestedTo, out var validationError))
        {
            return TicketOperationResult<TicketTrendReportDto>.BadRequest(validationError!);
        }

        var accessError = await ValidateActiveAdminAsync<TicketTrendReportDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        // Whole UTC days. Without bounds the trend covers the last 30 days, which keeps the output small.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var toDate = requestedTo.HasValue ? DateOnly.FromDateTime(requestedTo.Value.UtcDateTime) : today;
        var fromDate = requestedFrom.HasValue
            ? DateOnly.FromDateTime(requestedFrom.Value.UtcDateTime)
            : toDate.AddDays(-(DefaultTrendDays - 1));

        if (fromDate > toDate)
        {
            return TicketOperationResult<TicketTrendReportDto>.BadRequest("FromUtc cannot be later than ToUtc.");
        }

        var dayCount = toDate.DayNumber - fromDate.DayNumber + 1;
        if (dayCount > MaxTrendDays)
        {
            return TicketOperationResult<TicketTrendReportDto>.BadRequest(
                $"Ticket trend ranges cannot exceed {MaxTrendDays} days.");
        }

        var windowStart = new DateTimeOffset(fromDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var windowEndExclusive = new DateTimeOffset(toDate.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        var createdByDay = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.CreatedAtUtc >= windowStart && t.CreatedAtUtc < windowEndExclusive)
            .GroupBy(t => new { t.CreatedAtUtc.Year, t.CreatedAtUtc.Month, t.CreatedAtUtc.Day })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Day, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var resolvedByDay = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.ResolvedAtUtc != null
                        && t.ResolvedAtUtc >= windowStart
                        && t.ResolvedAtUtc < windowEndExclusive)
            .GroupBy(t => new
            {
                t.ResolvedAtUtc!.Value.Year,
                t.ResolvedAtUtc!.Value.Month,
                t.ResolvedAtUtc!.Value.Day
            })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Day, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var createdLookup = createdByDay.ToDictionary(x => (x.Year, x.Month, x.Day), x => x.Count);
        var resolvedLookup = resolvedByDay.ToDictionary(x => (x.Year, x.Month, x.Day), x => x.Count);

        var points = new List<TicketTrendPointDto>(dayCount);
        for (var day = fromDate; day <= toDate; day = day.AddDays(1))
        {
            var key = (day.Year, day.Month, day.Day);
            points.Add(new TicketTrendPointDto
            {
                Date = day,
                CreatedCount = createdLookup.GetValueOrDefault(key, 0),
                ResolvedCount = resolvedLookup.GetValueOrDefault(key, 0)
            });
        }

        return TicketOperationResult<TicketTrendReportDto>.Success(new TicketTrendReportDto
        {
            FromUtc = windowStart,
            ToUtc = windowEndExclusive,
            TotalCreated = points.Sum(p => p.CreatedCount),
            TotalResolved = points.Sum(p => p.ResolvedCount),
            Points = points
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<ReimbursementSummaryReportDto>> GetReimbursementSummaryAsync(
        ReportDateRangeQueryDto query,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryNormalizeDateRange(query, out var fromUtc, out var toUtc, out var validationError))
        {
            return TicketOperationResult<ReimbursementSummaryReportDto>.BadRequest(validationError!);
        }

        var accessError = await ValidateActiveAdminAsync<ReimbursementSummaryReportDto>(currentUserId, cancellationToken);
        if (accessError is not null)
        {
            return accessError;
        }

        IQueryable<ReimbursementDetail> baseQuery = _dbContext.ReimbursementDetails.AsNoTracking();
        if (fromUtc.HasValue)
        {
            var from = fromUtc.Value;
            baseQuery = baseQuery.Where(r => r.CreatedAtUtc >= from);
        }

        if (toUtc.HasValue)
        {
            var to = toUtc.Value;
            baseQuery = baseQuery.Where(r => r.CreatedAtUtc <= to);
        }

        var buckets = new List<ReimbursementStatusBucketDto>();
        foreach (var status in Enum.GetValues<ReimbursementRequestStatus>())
        {
            var totals = await ReimbursementService
                .ApplyRequestStatusFilter(_dbContext, baseQuery, status)
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Count = g.Count(),
                    RequestedAmount = g.Sum(r => r.RequestedAmount),
                    ApprovedAmount = g.Sum(r => r.ApprovedAmount ?? 0m)
                })
                .FirstOrDefaultAsync(cancellationToken);

            buckets.Add(new ReimbursementStatusBucketDto
            {
                Status = status,
                Count = totals?.Count ?? 0,
                RequestedAmount = totals?.RequestedAmount ?? 0m,
                ApprovedAmount = totals?.ApprovedAmount ?? 0m
            });
        }

        return TicketOperationResult<ReimbursementSummaryReportDto>.Success(new ReimbursementSummaryReportDto
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            TotalCount = buckets.Sum(b => b.Count),
            TotalRequestedAmount = buckets.Sum(b => b.RequestedAmount),
            TotalApprovedAmount = buckets.Sum(b => b.ApprovedAmount),
            ByStatus = buckets
        });
    }

    internal static IEnumerable<ValidationResult> ValidateDateRange(ReportDateRangeQueryDto query)
    {
        if (!TryNormalizeDateRange(query, out _, out _, out var errorMessage))
        {
            yield return new ValidationResult(
                errorMessage!,
                [nameof(ReportDateRangeQueryDto.FromUtc), nameof(ReportDateRangeQueryDto.ToUtc)]);
        }
    }

    private static bool TryNormalizeDateRange(
        ReportDateRangeQueryDto query,
        out DateTimeOffset? fromUtc,
        out DateTimeOffset? toUtc,
        out string? errorMessage)
    {
        fromUtc = query.FromUtc?.ToUniversalTime();
        toUtc = query.ToUtc?.ToUniversalTime();

        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
        {
            errorMessage = "FromUtc cannot be later than ToUtc.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    private static IQueryable<Ticket> ApplyTicketCreatedDateFilter(
        IQueryable<Ticket> query,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc)
    {
        if (fromUtc.HasValue)
        {
            var from = fromUtc.Value;
            query = query.Where(t => t.CreatedAtUtc >= from);
        }

        if (toUtc.HasValue)
        {
            var to = toUtc.Value;
            query = query.Where(t => t.CreatedAtUtc <= to);
        }

        return query;
    }

    private async Task<TicketOperationResult<T>?> ValidateActiveAdminAsync<T>(
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<T>.Forbidden("Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive || !roles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<T>.Forbidden("Only active administrators can access reporting endpoints.");
        }

        return null;
    }
}
