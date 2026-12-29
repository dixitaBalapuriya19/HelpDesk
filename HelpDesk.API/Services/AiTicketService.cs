using System.Data;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements AI priority recommendation lifecycle and on-demand ticket summarization with data minimization,
/// redaction, strict role enforcement, and graceful provider failure handling.
/// </summary>
public sealed class AiTicketService : IAiTicketService
{
    private const int MaxExplanationLength = 2000;
    private const int MaxSummaryLength = 4000;
    private const int MaxModelNameLength = 100;
    private const int MaxCommentsForSummary = 50;

    private readonly HelpDeskDbContext _dbContext;
    private readonly IAiProvider _aiProvider;
    private readonly INotificationService _notificationService;
    private readonly AiOptions _options;
    private readonly ILogger<AiTicketService> _logger;

    public AiTicketService(
        HelpDeskDbContext dbContext,
        IAiProvider aiProvider,
        INotificationService notificationService,
        IOptions<AiOptions> options,
        ILogger<AiTicketService> logger)
    {
        _dbContext = dbContext;
        _aiProvider = aiProvider;
        _notificationService = notificationService;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task GeneratePriorityRecommendationForNewTicketAsync(
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        await ProcessPriorityRecommendationWorkAsync(ticketId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<AiPriorityWorkOutcome> ProcessPriorityRecommendationWorkAsync(
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || ticketId == Guid.Empty)
        {
            return AiPriorityWorkOutcome.Success();
        }

        try
        {
            var alreadyRecommended = await _dbContext.AIPriorityRecommendations
                .AsNoTracking()
                .AnyAsync(r => r.TicketId == ticketId, cancellationToken);

            if (alreadyRecommended)
            {
                return AiPriorityWorkOutcome.Success();
            }

            var ticketInfo = await _dbContext.Tickets
                .AsNoTracking()
                .Where(t => t.Id == ticketId)
                .Select(t => new
                {
                    t.Id,
                    t.Title,
                    t.Description,
                    CategoryName = t.SubCategory.Category.Name,
                    SubCategoryName = t.SubCategory.Name,
                    t.SubCategory.DefaultPriority
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (ticketInfo is null)
            {
                return AiPriorityWorkOutcome.Success();
            }

            var input = new AiPriorityRecommendationInput(
                ticketInfo.CategoryName,
                ticketInfo.SubCategoryName,
                ticketInfo.DefaultPriority,
                AiRedactionHelper.Redact(ticketInfo.Title, 200),
                AiRedactionHelper.Redact(ticketInfo.Description, 2000));

            var output = await _aiProvider.RecommendPriorityAsync(input, cancellationToken);
            if (!Enum.IsDefined(output.RecommendedPriority) || string.IsNullOrWhiteSpace(output.Explanation))
            {
                _logger.LogWarning(
                    "AI provider returned invalid priority recommendation output for ticket {TicketId}.",
                    ticketId);
                return AiPriorityWorkOutcome.Failure("Invalid AI priority recommendation output.");
            }

            var recommendation = new AIPriorityRecommendation
            {
                Id = Guid.NewGuid(),
                TicketId = ticketInfo.Id,
                RecommendedPriority = output.RecommendedPriority,
                Explanation = ClampString(output.Explanation.Trim(), MaxExplanationLength),
                ModelName = ClampNullableString(output.ModelName, MaxModelNameLength),
                IsAccepted = null,
                ReviewedByUserId = null,
                ReviewedAtUtc = null,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };

            _dbContext.AIPriorityRecommendations.Add(recommendation);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return AiPriorityWorkOutcome.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "AI priority recommendation skipped safely for ticket {TicketId} due to {ExceptionType}.",
                ticketId,
                ex.GetType().Name);
            return AiPriorityWorkOutcome.Failure(ex.GetType().Name);
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AiPriorityRecommendationResponseDto>> GetPriorityRecommendationAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessError = await ValidateTicketAiAccessAsync<AiPriorityRecommendationResponseDto>(
            ticketId,
            currentUserId,
            cancellationToken);

        if (accessError is not null)
        {
            return accessError;
        }

        var recommendation = await _dbContext.AIPriorityRecommendations
            .AsNoTracking()
            .Where(r => r.TicketId == ticketId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenByDescending(r => r.Id)
            .Select(r => new AiPriorityRecommendationResponseDto
            {
                Id = r.Id,
                TicketId = r.TicketId,
                RecommendedPriority = r.RecommendedPriority,
                Explanation = r.Explanation,
                ModelName = r.ModelName,
                IsAccepted = r.IsAccepted,
                ReviewedByUserId = r.ReviewedByUserId,
                ReviewedByName = r.ReviewedByUser != null
                    ? (r.ReviewedByUser.FirstName + " " + r.ReviewedByUser.LastName).Trim()
                    : null,
                ReviewedAtUtc = r.ReviewedAtUtc,
                CreatedAtUtc = r.CreatedAtUtc
            })
            .FirstOrDefaultAsync(cancellationToken);

        // A visible ticket without a recommendation is not an error: return an empty success
        // (the controller maps it to 204 No Content) so browsers do not log a 404.
        return TicketOperationResult<AiPriorityRecommendationResponseDto>.Success(recommendation!);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AiPriorityRecommendationResponseDto>> ReviewPriorityRecommendationAsync(
        Guid ticketId,
        ReviewAiPriorityRecommendationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.Accept.HasValue)
        {
            return TicketOperationResult<AiPriorityRecommendationResponseDto>.BadRequest("Accept decision is required.");
        }

        string? normalizedReason = null;
        if (request.Accept.Value && !TicketPriorityService.TryNormalizeReason(request.Reason, out normalizedReason, out var reasonError))
        {
            return TicketOperationResult<AiPriorityRecommendationResponseDto>.BadRequest(reasonError!);
        }

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<AiPriorityRecommendationResponseDto>.Forbidden("Authenticated user identifier is invalid.");
        }

        var (isActive, roles, reviewerName) = await TicketService.GetServerSideUserAccessWithNameAsync(
            _dbContext,
            currentUserId,
            cancellationToken);
        if (!isActive)
        {
            return TicketOperationResult<AiPriorityRecommendationResponseDto>.Forbidden("User account is inactive or does not exist.");
        }

        var isAdmin = roles.Contains(AppRoles.Admin);
        var isAssignee = roles.Contains(AppRoles.Assignee);
        var isRequester = roles.Contains(AppRoles.Requester);

        if (!isAdmin && !isAssignee)
        {
            return TicketOperationResult<AiPriorityRecommendationResponseDto>.Forbidden(
                "Only an administrator or the currently assigned assignee can review AI priority recommendations.");
        }

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<AiPriorityRecommendationResponseDto>.NotFound("Ticket was not found.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        Ticket? ticket = null;
        AIPriorityRecommendation? recommendation = null;
        TicketPriorityHistory? priorityHistory = null;
        IReadOnlyList<Notification> stagedNotifications = [];

        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                $"HelpDesk_TicketAssignment:{ticketId:N}",
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            ticket = await _dbContext.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
            if (ticket is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                return TicketOperationResult<AiPriorityRecommendationResponseDto>.NotFound("Ticket was not found.");
            }

            var isAssignedToCaller = isAssignee && ticket.AssignedToId == currentUserId;
            var canViewTicket = isAdmin || isAssignedToCaller || (isRequester && ticket.RequesterId == currentUserId);
            if (!canViewTicket)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                return TicketOperationResult<AiPriorityRecommendationResponseDto>.NotFound("Ticket was not found.");
            }

            if (!isAdmin && !isAssignedToCaller)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                return TicketOperationResult<AiPriorityRecommendationResponseDto>.Forbidden(
                    "Only an administrator or the currently assigned assignee can review AI priority recommendations.");
            }

            // The response carries the AI explanation, which someone never reads on a ticket they raised.
            if (ticket.RequesterId == currentUserId)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                return TicketOperationResult<AiPriorityRecommendationResponseDto>.Forbidden(
                    "You cannot review AI priority recommendations on a ticket you raised.");
            }

            recommendation = await _dbContext.AIPriorityRecommendations
                .OrderByDescending(r => r.CreatedAtUtc)
                .ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync(r => r.TicketId == ticket.Id, cancellationToken);

            if (recommendation is null)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, ticket);
                return TicketOperationResult<AiPriorityRecommendationResponseDto>.NotFound(
                    "No AI priority recommendation exists for this ticket.");
            }

            if (recommendation.IsAccepted.HasValue)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, recommendation, ticket);
                return TicketOperationResult<AiPriorityRecommendationResponseDto>.BadRequest(
                    "This AI priority recommendation has already been reviewed.");
            }

            var now = DateTimeOffset.UtcNow;
            recommendation.IsAccepted = request.Accept.Value;
            recommendation.ReviewedByUserId = currentUserId;
            recommendation.ReviewedAtUtc = now;

            if (request.Accept.Value && ticket.Priority != recommendation.RecommendedPriority)
            {
                var oldPriority = ticket.Priority;
                var newPriority = recommendation.RecommendedPriority;

                ticket.Priority = newPriority;
                ticket.UpdatedAtUtc = now;

                priorityHistory = new TicketPriorityHistory
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticket.Id,
                    OldPriority = oldPriority,
                    NewPriority = newPriority,
                    ChangedByUserId = currentUserId,
                    Reason = normalizedReason,
                    ChangedAtUtc = now
                };
                _dbContext.TicketPriorityHistories.Add(priorityHistory);

                IReadOnlyCollection<Guid> candidateUserIds = ticket.AssignedToId.HasValue
                    ? [ticket.RequesterId, ticket.AssignedToId.Value]
                    : [ticket.RequesterId];

                stagedNotifications = await _notificationService.StageTicketNotificationsAsync(
                    ticket.Id,
                    candidateUserIds,
                    includeActiveAdmins: false,
                    excludedActorUserId: currentUserId,
                    title: "Ticket priority updated",
                    message: $"Ticket {ticket.TicketNumber} priority changed to {newPriority}.",
                    notificationType: NotificationTypes.TicketPriorityChanged,
                    createdAtUtc: now,
                    cancellationToken);
            }

            await _dbContext.SaveChangesAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);

            return TicketOperationResult<AiPriorityRecommendationResponseDto>.Success(new AiPriorityRecommendationResponseDto
            {
                Id = recommendation.Id,
                TicketId = recommendation.TicketId,
                RecommendedPriority = recommendation.RecommendedPriority,
                Explanation = recommendation.Explanation,
                ModelName = recommendation.ModelName,
                IsAccepted = recommendation.IsAccepted,
                ReviewedByUserId = recommendation.ReviewedByUserId,
                ReviewedByName = reviewerName,
                ReviewedAtUtc = recommendation.ReviewedAtUtc,
                CreatedAtUtc = recommendation.CreatedAtUtc
            });
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            foreach (var notification in stagedNotifications)
            {
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, notification);
            }

            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, priorityHistory, recommendation, ticket);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketSummaryResponseDto>> GetTicketSummaryAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessError = await ValidateTicketAiAccessAsync<TicketSummaryResponseDto>(
            ticketId,
            currentUserId,
            cancellationToken);

        if (accessError is not null)
        {
            return accessError;
        }

        var summary = await _dbContext.TicketSummaries
            .AsNoTracking()
            .Where(s => s.TicketId == ticketId)
            .OrderByDescending(s => s.GeneratedAtUtc)
            .ThenByDescending(s => s.Id)
            .Select(s => new
            {
                s.Id,
                s.TicketId,
                s.SummaryText,
                s.ModelName,
                s.GeneratedByUserId,
                GeneratedByName = (s.GeneratedByUser.FirstName + " " + s.GeneratedByUser.LastName).Trim(),
                s.GeneratedAtUtc,
                s.SourceUpdatedAtUtc
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (summary is null)
        {
            return TicketOperationResult<TicketSummaryResponseDto>.NotFound("No AI summary exists for this ticket yet.");
        }

        var currentSourceUpdatedAtUtc = await ComputeTicketSourceUpdatedAtUtcAsync(ticketId, cancellationToken);

        return TicketOperationResult<TicketSummaryResponseDto>.Success(new TicketSummaryResponseDto
        {
            Id = summary.Id,
            TicketId = summary.TicketId,
            SummaryText = summary.SummaryText,
            ModelName = summary.ModelName,
            GeneratedByUserId = summary.GeneratedByUserId,
            GeneratedByName = summary.GeneratedByName,
            GeneratedAtUtc = summary.GeneratedAtUtc,
            SourceUpdatedAtUtc = summary.SourceUpdatedAtUtc,
            IsStale = summary.SourceUpdatedAtUtc < currentSourceUpdatedAtUtc
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<TicketSummaryResponseDto>> GenerateOrRefreshSummaryAsync(
        Guid ticketId,
        bool refresh,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessError = await ValidateTicketAiAccessAsync<TicketSummaryResponseDto>(
            ticketId,
            currentUserId,
            cancellationToken);

        if (accessError is not null)
        {
            return accessError;
        }

        var sourceUpdatedAtUtc = await ComputeTicketSourceUpdatedAtUtcAsync(ticketId, cancellationToken);

        if (!refresh)
        {
            var existing = await _dbContext.TicketSummaries
                .AsNoTracking()
                .Where(s => s.TicketId == ticketId)
                .OrderByDescending(s => s.GeneratedAtUtc)
                .ThenByDescending(s => s.Id)
                .Select(s => new TicketSummaryResponseDto
                {
                    Id = s.Id,
                    TicketId = s.TicketId,
                    SummaryText = s.SummaryText,
                    ModelName = s.ModelName,
                    GeneratedByUserId = s.GeneratedByUserId,
                    GeneratedByName = (s.GeneratedByUser.FirstName + " " + s.GeneratedByUser.LastName).Trim(),
                    GeneratedAtUtc = s.GeneratedAtUtc,
                    SourceUpdatedAtUtc = s.SourceUpdatedAtUtc,
                    IsStale = false
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (existing is not null && existing.SourceUpdatedAtUtc >= sourceUpdatedAtUtc)
            {
                return TicketOperationResult<TicketSummaryResponseDto>.Success(existing);
            }
        }

        if (!_options.Enabled)
        {
            return TicketOperationResult<TicketSummaryResponseDto>.BadRequest("AI integration is currently disabled.");
        }

        var ticket = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(t => new
            {
                t.Id,
                t.TicketNumber,
                t.Title,
                t.Description,
                t.Status,
                t.Priority,
                CategoryName = t.SubCategory.Category.Name,
                SubCategoryName = t.SubCategory.Name
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (ticket is null)
        {
            return TicketOperationResult<TicketSummaryResponseDto>.NotFound("Ticket was not found.");
        }

        var comments = await _dbContext.TicketComments
            .AsNoTracking()
            .Where(c => c.TicketId == ticketId)
            .OrderByDescending(c => c.CreatedAtUtc)
            .ThenByDescending(c => c.Id)
            .Take(MaxCommentsForSummary)
            .Select(c => new
            {
                c.IsInternal,
                c.CreatedAtUtc,
                c.Message
            })
            .ToListAsync(cancellationToken);

        comments.Reverse();

        var statusHistory = await _dbContext.TicketStatusHistories
            .AsNoTracking()
            .Where(h => h.TicketId == ticketId)
            .OrderBy(h => h.ChangedAtUtc)
            .ThenBy(h => h.Id)
            .Select(h => new { h.OldStatus, h.NewStatus, h.ChangedAtUtc })
            .ToListAsync(cancellationToken);

        var latestApprovalStatus = await _dbContext.Approvals
            .AsNoTracking()
            .Where(a => a.TicketId == ticketId)
            .OrderByDescending(a => a.RequestedAtUtc)
            .ThenByDescending(a => a.Id)
            .Select(a => (ApprovalStatus?)a.ApprovalStatus)
            .FirstOrDefaultAsync(cancellationToken);

        var summaryInput = new AiTicketSummaryInput(
            ticket.TicketNumber,
            ticket.CategoryName,
            ticket.SubCategoryName,
            ticket.Status,
            ticket.Priority,
            AiRedactionHelper.Redact(ticket.Title, 200),
            AiRedactionHelper.Redact(ticket.Description, 2000),
            comments.Select(c => new AiSummaryCommentItem(
                c.IsInternal,
                c.CreatedAtUtc,
                AiRedactionHelper.Redact(c.Message, 1000))).ToList(),
            statusHistory.Select(h =>
                $"{h.OldStatus?.ToString() ?? "None"} -> {h.NewStatus} ({h.ChangedAtUtc:O})").ToList(),
            latestApprovalStatus?.ToString());

        AiTicketSummaryOutput output;
        try
        {
            output = await _aiProvider.SummarizeTicketAsync(summaryInput, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "AI ticket summarization failed for ticket {TicketId} due to {ExceptionType}.",
                ticketId,
                ex.GetType().Name);

            return TicketOperationResult<TicketSummaryResponseDto>.Unexpected(
                "AI provider failed to generate a ticket summary at this time.");
        }

        if (string.IsNullOrWhiteSpace(output.SummaryText))
        {
            return TicketOperationResult<TicketSummaryResponseDto>.Unexpected(
                "AI provider returned an empty ticket summary.");
        }

        var normalizedSummaryText = ClampString(output.SummaryText.Trim(), MaxSummaryLength);
        var normalizedModelName = ClampNullableString(output.ModelName, MaxModelNameLength);
        var now = DateTimeOffset.UtcNow;

        TicketSummary? savedSummary = null;
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        try
        {
            await SqlServerTransactionHelper.AcquireAppLockAsync(
                _dbContext,
                transaction,
                $"HelpDesk_TicketSummary:{ticketId:N}",
                SqlServerTransactionHelper.DefaultLockTimeoutMs,
                cancellationToken);

            var currentSourceUpdatedAtUtc = await ComputeTicketSourceUpdatedAtUtcAsync(ticketId, cancellationToken);
            var existingSummary = await _dbContext.TicketSummaries
                .FirstOrDefaultAsync(s => s.TicketId == ticketId, cancellationToken);

            if (currentSourceUpdatedAtUtc > sourceUpdatedAtUtc)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, existingSummary);

                _logger.LogInformation(
                    "Discarded stale AI summary for ticket {TicketId} because ticket source changed during AI generation.",
                    ticketId);

                if (existingSummary is not null)
                {
                    return TicketOperationResult<TicketSummaryResponseDto>.Success(
                        await BuildSummaryDtoAsync(
                            existingSummary,
                            isStale: existingSummary.SourceUpdatedAtUtc < currentSourceUpdatedAtUtc,
                            cancellationToken));
                }

                return TicketOperationResult<TicketSummaryResponseDto>.Conflict(
                    "Ticket was updated while generating the AI summary. Please retry.");
            }

            if (existingSummary is not null && existingSummary.SourceUpdatedAtUtc > sourceUpdatedAtUtc)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, existingSummary);

                return TicketOperationResult<TicketSummaryResponseDto>.Success(
                    await BuildSummaryDtoAsync(
                        existingSummary,
                        isStale: existingSummary.SourceUpdatedAtUtc < currentSourceUpdatedAtUtc,
                        cancellationToken));
            }

            if (existingSummary is null)
            {
                savedSummary = new TicketSummary
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticketId,
                    SummaryText = normalizedSummaryText,
                    ModelName = normalizedModelName,
                    GeneratedByUserId = currentUserId,
                    GeneratedAtUtc = now,
                    SourceUpdatedAtUtc = sourceUpdatedAtUtc
                };

                _dbContext.TicketSummaries.Add(savedSummary);
            }
            else
            {
                existingSummary.SummaryText = normalizedSummaryText;
                existingSummary.ModelName = normalizedModelName;
                existingSummary.GeneratedByUserId = currentUserId;
                existingSummary.GeneratedAtUtc = now;
                existingSummary.SourceUpdatedAtUtc = sourceUpdatedAtUtc;
                savedSummary = existingSummary;
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (SqlServerTransactionHelper.IsUniqueConstraintViolation(ex))
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, savedSummary);

            var winningSummary = await _dbContext.TicketSummaries
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.TicketId == ticketId, cancellationToken);

            if (winningSummary is not null)
            {
                var latestSourceUpdatedAtUtc = await ComputeTicketSourceUpdatedAtUtcAsync(ticketId, cancellationToken);
                return TicketOperationResult<TicketSummaryResponseDto>.Success(
                    await BuildSummaryDtoAsync(
                        winningSummary,
                        isStale: winningSummary.SourceUpdatedAtUtc < latestSourceUpdatedAtUtc,
                        cancellationToken));
            }

            return TicketOperationResult<TicketSummaryResponseDto>.Conflict(
                "A concurrent summary update occurred. Please retry.");
        }
        catch (Exception)
        {
            await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
            SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, savedSummary);
            throw;
        }

        return TicketOperationResult<TicketSummaryResponseDto>.Success(
            await BuildSummaryDtoAsync(savedSummary, isStale: false, cancellationToken));
    }

    private async Task<TicketSummaryResponseDto> BuildSummaryDtoAsync(
        TicketSummary summary,
        bool isStale,
        CancellationToken cancellationToken)
    {
        var generatorName = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == summary.GeneratedByUserId)
            .Select(u => (u.FirstName + " " + u.LastName).Trim())
            .FirstOrDefaultAsync(cancellationToken);

        return new TicketSummaryResponseDto
        {
            Id = summary.Id,
            TicketId = summary.TicketId,
            SummaryText = summary.SummaryText,
            ModelName = summary.ModelName,
            GeneratedByUserId = summary.GeneratedByUserId,
            GeneratedByName = generatorName ?? string.Empty,
            GeneratedAtUtc = summary.GeneratedAtUtc,
            SourceUpdatedAtUtc = summary.SourceUpdatedAtUtc,
            IsStale = isStale
        };
    }

    private async Task<TicketOperationResult<T>?> ValidateTicketAiAccessAsync<T>(
        Guid ticketId,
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
        if (!isActive)
        {
            return TicketOperationResult<T>.Forbidden("User account is inactive or does not exist.");
        }

        var isAdmin = roles.Contains(AppRoles.Admin);
        var isAssignee = roles.Contains(AppRoles.Assignee);
        var isRequester = roles.Contains(AppRoles.Requester);

        if (!isAdmin && !isAssignee)
        {
            return TicketOperationResult<T>.Forbidden(
                "Only an administrator or the currently assigned assignee can access ticket AI features.");
        }

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<T>.NotFound("Ticket was not found.");
        }

        var visibleTicket = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.Id, t.AssignedToId, t.RequesterId })
            .FirstOrDefaultAsync(cancellationToken);

        if (visibleTicket is null)
        {
            return TicketOperationResult<T>.NotFound("Ticket was not found.");
        }

        var isAssignedToCaller = isAssignee && visibleTicket.AssignedToId == currentUserId;

        // Summaries draw on internal comments, so a requester never reads them on their own ticket.
        if (visibleTicket.RequesterId == currentUserId || (!isAdmin && !isAssignedToCaller))
        {
            return TicketOperationResult<T>.Forbidden(
                "Only an administrator or the currently assigned assignee can access ticket AI features.");
        }

        _ = isRequester;
        return null;
    }

    private async Task<DateTimeOffset> ComputeTicketSourceUpdatedAtUtcAsync(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        var timestamps = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Id == ticketId)
            .Select(t => new
            {
                TicketTime = t.UpdatedAtUtc ?? t.CreatedAtUtc,
                LatestCommentTime = _dbContext.TicketComments
                    .Where(c => c.TicketId == ticketId)
                    .Max(c => (DateTimeOffset?)c.CreatedAtUtc),
                LatestStatusTime = _dbContext.TicketStatusHistories
                    .Where(h => h.TicketId == ticketId)
                    .Max(h => (DateTimeOffset?)h.ChangedAtUtc),
                LatestApprovalTime = _dbContext.Approvals
                    .Where(a => a.TicketId == ticketId)
                    .Max(a => (DateTimeOffset?)(a.DecidedAtUtc ?? a.RequestedAtUtc))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (timestamps is null)
        {
            return default;
        }

        var max = timestamps.TicketTime;
        if (timestamps.LatestCommentTime.HasValue && timestamps.LatestCommentTime.Value > max)
        {
            max = timestamps.LatestCommentTime.Value;
        }
        if (timestamps.LatestStatusTime.HasValue && timestamps.LatestStatusTime.Value > max)
        {
            max = timestamps.LatestStatusTime.Value;
        }
        if (timestamps.LatestApprovalTime.HasValue && timestamps.LatestApprovalTime.Value > max)
        {
            max = timestamps.LatestApprovalTime.Value;
        }

        return max;
    }

    private static string ClampString(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static string? ClampNullableString(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
