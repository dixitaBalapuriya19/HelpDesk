namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Enqueues newly created tickets for asynchronous AI priority recommendation generation.
/// </summary>
public interface IAiPriorityRecommendationQueue
{
    ValueTask EnqueueAsync(Guid ticketId, CancellationToken cancellationToken = default);
}
