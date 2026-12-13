using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Services.Helpers;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Generates advisory AI ticket assignment recommendations for Admins using authoritative eligibility and workload data.
/// </summary>
public interface IAssignmentRecommendationService
{
    Task<TicketOperationResult<AssignmentRecommendationResponseDto>> RecommendAsync(
        Guid ticketId,
        Guid adminUserId,
        CancellationToken cancellationToken = default);
}
