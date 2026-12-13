using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Ai;

/// <summary>
/// Safe projection of an AI-generated ticket priority recommendation and its review state.
/// </summary>
public sealed class AiPriorityRecommendationResponseDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public TicketPriority RecommendedPriority { get; init; }

    public string Explanation { get; init; } = string.Empty;

    public string? ModelName { get; init; }

    public bool? IsAccepted { get; init; }

    public Guid? ReviewedByUserId { get; init; }

    public string? ReviewedByName { get; init; }

    public DateTimeOffset? ReviewedAtUtc { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }
}
