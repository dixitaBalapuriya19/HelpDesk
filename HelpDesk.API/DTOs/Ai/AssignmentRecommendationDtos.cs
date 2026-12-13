namespace HelpDesk.API.DTOs.Ai;

/// <summary>
/// Canonical status values returned by the AI assignment recommendation endpoint.
/// </summary>
public static class AssignmentRecommendationStatuses
{
    public const string Success = "Success";
    public const string NoEligibleCandidates = "NoEligibleCandidates";
    public const string AiUnavailable = "AiUnavailable";
    public const string InvalidAiResponse = "InvalidAiResponse";
}

/// <summary>
/// Represents a single backend-validated assignee recommendation for a ticket.
/// </summary>
public sealed class AssignmentCandidateRecommendationDto
{
    public Guid AssigneeId { get; set; }

    public string AssigneeName { get; set; } = string.Empty;

    public int Rank { get; set; }

    public string Explanation { get; set; } = string.Empty;

    public int OpenWorkloadCount { get; set; }
}

/// <summary>
/// Advisory assignment recommendation response returned to an Admin.
/// </summary>
public sealed class AssignmentRecommendationResponseDto
{
    public Guid TicketId { get; set; }

    public string TicketNumber { get; set; } = string.Empty;

    public string Status { get; set; } = AssignmentRecommendationStatuses.Success;

    public string Message { get; set; } = string.Empty;

    public IReadOnlyList<AssignmentCandidateRecommendationDto> Recommendations { get; set; } = [];
}
