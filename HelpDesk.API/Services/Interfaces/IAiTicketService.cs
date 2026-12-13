using HelpDesk.API.DTOs.Ai;

namespace HelpDesk.API.Services.Interfaces;

public sealed record AiPriorityWorkOutcome(bool Completed, string? SanitizedError = null)
{
    public static AiPriorityWorkOutcome Success() => new(true, null);

    public static AiPriorityWorkOutcome Failure(string sanitizedError) => new(false, sanitizedError);
}

/// <summary>
/// Coordinates AI priority recommendations and on-demand ticket summarization with strict privacy and authorization.
/// </summary>
public interface IAiTicketService
{
    Task GeneratePriorityRecommendationForNewTicketAsync(
        Guid ticketId,
        CancellationToken cancellationToken = default);

    Task<AiPriorityWorkOutcome> ProcessPriorityRecommendationWorkAsync(
        Guid ticketId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<AiPriorityRecommendationResponseDto>> GetPriorityRecommendationAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<AiPriorityRecommendationResponseDto>> ReviewPriorityRecommendationAsync(
        Guid ticketId,
        ReviewAiPriorityRecommendationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<TicketSummaryResponseDto>> GetTicketSummaryAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<TicketSummaryResponseDto>> GenerateOrRefreshSummaryAsync(
        Guid ticketId,
        bool refresh,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
