using System.Text.Json;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Services;

/// <summary>
/// Evaluates authoritative eligible and available assignees for a ticket and returns advisory Gemini recommendations.
/// Never performs or modifies actual ticket assignments.
/// </summary>
public sealed class AssignmentRecommendationService : IAssignmentRecommendationService
{
    private sealed record CandidateInfo(
        Guid AssigneeId,
        string AssigneeName,
        int OpenWorkloadCount,
        string CandidateKey);

    private readonly HelpDeskDbContext _dbContext;
    private readonly IAiProvider _aiProvider;
    private readonly AiOptions _aiOptions;
    private readonly ILogger<AssignmentRecommendationService> _logger;

    public AssignmentRecommendationService(
        HelpDeskDbContext dbContext,
        IAiProvider aiProvider,
        IOptions<AiOptions> aiOptions,
        ILogger<AssignmentRecommendationService> logger)
    {
        _dbContext = dbContext;
        _aiProvider = aiProvider;
        _aiOptions = aiOptions.Value;
        _logger = logger;
    }

    public async Task<TicketOperationResult<AssignmentRecommendationResponseDto>> RecommendAsync(
        Guid ticketId,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<AssignmentRecommendationResponseDto>.NotFound("Ticket was not found.");
        }

        var (adminActive, adminRoles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            adminUserId,
            cancellationToken);
        if (!adminActive || !adminRoles.Contains(AppRoles.Admin))
        {
            return TicketOperationResult<AssignmentRecommendationResponseDto>.Forbidden(
                "Only active administrators can request assignment recommendations.");
        }

        var ticket = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(t => new
            {
                t.Id,
                t.TicketNumber,
                t.RequesterId,
                t.SubCategoryId,
                SubCategoryName = t.SubCategory.Name,
                CategoryName = t.SubCategory.Category.Name,
                t.Priority,
                t.Title,
                t.Description
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (ticket is null)
        {
            return TicketOperationResult<AssignmentRecommendationResponseDto>.NotFound("Ticket was not found.");
        }

        // Candidate workloads and reasoning are staff content, withheld on a ticket the caller raised.
        // Assigning the ticket is unaffected.
        if (ticket.RequesterId == adminUserId)
        {
            return TicketOperationResult<AssignmentRecommendationResponseDto>.Forbidden(
                "Assignment recommendations are not available on a ticket you raised.");
        }

        var normalizedAssigneeRole = AppRoles.Assignee.ToUpperInvariant();
        var eligibleAssignees = await (
            from m in _dbContext.AssigneeCategoryMappings.AsNoTracking()
            join u in _dbContext.Users.AsNoTracking() on m.AssigneeId equals u.Id
            join ur in _dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            join a in _dbContext.AssigneeAvailabilities.AsNoTracking() on u.Id equals a.AssigneeId
            where m.SubCategoryId == ticket.SubCategoryId
                  && u.IsActive
                  && r.NormalizedName == normalizedAssigneeRole
                  && a.IsAvailable
            select new
            {
                u.Id,
                Name = (u.FirstName + " " + u.LastName).Trim()
            }
        ).Distinct().ToListAsync(cancellationToken);

        if (eligibleAssignees.Count == 0)
        {
            return TicketOperationResult<AssignmentRecommendationResponseDto>.Success(new AssignmentRecommendationResponseDto
            {
                TicketId = ticket.Id,
                TicketNumber = ticket.TicketNumber,
                Status = AssignmentRecommendationStatuses.NoEligibleCandidates,
                Message = "No eligible and available assignees are mapped to this ticket's subcategory.",
                Recommendations = []
            });
        }

        var eligibleIds = eligibleAssignees.Select(e => e.Id).ToList();
        var workloads = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Id != ticket.Id
                        && t.AssignedToId.HasValue
                        && eligibleIds.Contains(t.AssignedToId.Value)
                        && t.Status != TicketStatus.Resolved)
            .GroupBy(t => t.AssignedToId!.Value)
            .Select(g => new { AssigneeId = g.Key, OpenCount = g.Count() })
            .ToDictionaryAsync(x => x.AssigneeId, x => x.OpenCount, cancellationToken);

        var candidates = eligibleAssignees
            .Select(e => new
            {
                e.Id,
                e.Name,
                Workload = workloads.TryGetValue(e.Id, out var count) ? count : 0
            })
            .OrderBy(x => x.Workload)
            .ThenBy(x => x.Id)
            .Select((c, idx) => new CandidateInfo(
                c.Id,
                c.Name,
                c.Workload,
                ToCandidateKey(idx)))
            .ToList();

        if (!_aiOptions.Enabled || !_aiOptions.TryValidate(out _))
        {
            return TicketOperationResult<AssignmentRecommendationResponseDto>.Success(new AssignmentRecommendationResponseDto
            {
                TicketId = ticket.Id,
                TicketNumber = ticket.TicketNumber,
                Status = AssignmentRecommendationStatuses.AiUnavailable,
                Message = "AI recommendations are currently disabled. You can still use manual or automatic assignment.",
                Recommendations = []
            });
        }

        var candidateMap = candidates.ToDictionary(c => c.CandidateKey, StringComparer.OrdinalIgnoreCase);

        var providerInput = new AiAssignmentRecommendationInput(
            ticket.CategoryName,
            ticket.SubCategoryName,
            ticket.Priority,
            AiRedactionHelper.Redact(ticket.Title),
            AiRedactionHelper.Redact(ticket.Description),
            candidates
                .Select(c => new AiAssignmentCandidateInput(c.CandidateKey, c.OpenWorkloadCount))
                .ToList());

        try
        {
            var output = await _aiProvider.RecommendAssigneesAsync(providerInput, cancellationToken);
            var rawRecommendations = output.Recommendations ?? [];
            if (rawRecommendations.Count == 0 || rawRecommendations.Count > candidates.Count)
            {
                return InvalidAiResponseResult(ticket.Id, ticket.TicketNumber);
            }

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenRanks = new HashSet<int>();
            var validated = new List<AssignmentCandidateRecommendationDto>();

            foreach (var rec in rawRecommendations.OrderBy(r => r.Rank))
            {
                if (rec.Rank <= 0 ||
                    rec.Rank > candidates.Count ||
                    !seenRanks.Add(rec.Rank) ||
                    string.IsNullOrWhiteSpace(rec.Explanation))
                {
                    return InvalidAiResponseResult(ticket.Id, ticket.TicketNumber);
                }

                var key = rec.CandidateKey?.Trim() ?? string.Empty;
                if (!candidateMap.TryGetValue(key, out var matched) || !seenKeys.Add(matched.CandidateKey))
                {
                    return InvalidAiResponseResult(ticket.Id, ticket.TicketNumber);
                }

                validated.Add(new AssignmentCandidateRecommendationDto
                {
                    AssigneeId = matched.AssigneeId,
                    AssigneeName = matched.AssigneeName,
                    Rank = rec.Rank,
                    Explanation = rec.Explanation.Trim(),
                    OpenWorkloadCount = matched.OpenWorkloadCount
                });
            }

            return TicketOperationResult<AssignmentRecommendationResponseDto>.Success(new AssignmentRecommendationResponseDto
            {
                TicketId = ticket.Id,
                TicketNumber = ticket.TicketNumber,
                Status = AssignmentRecommendationStatuses.Success,
                Message = "Advisory assignment recommendations generated. Select a candidate and confirm to assign.",
                Recommendations = validated
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            _logger.LogWarning(
                "Assignment recommendation AI response was invalid ({ExceptionType}) for ticket {TicketId}.",
                ex.GetType().Name,
                ticket.Id);

            return TicketOperationResult<AssignmentRecommendationResponseDto>.Success(new AssignmentRecommendationResponseDto
            {
                TicketId = ticket.Id,
                TicketNumber = ticket.TicketNumber,
                Status = AssignmentRecommendationStatuses.InvalidAiResponse,
                Message = "AI returned an invalid recommendation format. Please use manual or automatic assignment.",
                Recommendations = []
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Assignment recommendation AI provider failed ({ExceptionType}) for ticket {TicketId}.",
                ex.GetType().Name,
                ticket.Id);

            return TicketOperationResult<AssignmentRecommendationResponseDto>.Success(new AssignmentRecommendationResponseDto
            {
                TicketId = ticket.Id,
                TicketNumber = ticket.TicketNumber,
                Status = AssignmentRecommendationStatuses.AiUnavailable,
                Message = "AI recommendation service is temporarily unavailable. You can still use manual or automatic assignment.",
                Recommendations = []
            });
        }
    }

    private static TicketOperationResult<AssignmentRecommendationResponseDto> InvalidAiResponseResult(
        Guid ticketId,
        string ticketNumber) =>
        TicketOperationResult<AssignmentRecommendationResponseDto>.Success(new AssignmentRecommendationResponseDto
        {
            TicketId = ticketId,
            TicketNumber = ticketNumber,
            Status = AssignmentRecommendationStatuses.InvalidAiResponse,
            Message = "AI returned an invalid recommendation format. Please use manual or automatic assignment.",
            Recommendations = []
        });

    private static string ToCandidateKey(int zeroBasedIndex) =>
        zeroBasedIndex < 26
            ? $"Candidate {(char)('A' + zeroBasedIndex)}"
            : $"Candidate {zeroBasedIndex + 1}";
}
