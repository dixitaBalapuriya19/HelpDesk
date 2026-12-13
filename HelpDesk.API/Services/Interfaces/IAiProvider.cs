using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Services.Interfaces;

public sealed record AiPriorityRecommendationInput(
    string CategoryName,
    string SubCategoryName,
    TicketPriority DefaultPriority,
    string RedactedTitle,
    string RedactedDescription);

public sealed record AiPriorityRecommendationOutput(
    TicketPriority RecommendedPriority,
    string Explanation,
    string ModelName);

public sealed record AiSummaryCommentItem(
    bool IsInternal,
    DateTimeOffset CreatedAtUtc,
    string RedactedMessage);

public sealed record AiTicketSummaryInput(
    string TicketNumber,
    string CategoryName,
    string SubCategoryName,
    TicketStatus Status,
    TicketPriority Priority,
    string RedactedTitle,
    string RedactedDescription,
    IReadOnlyList<AiSummaryCommentItem> Comments,
    IReadOnlyList<string> StatusTimeline,
    string? ApprovalStatusSummary);

public sealed record AiTicketSummaryOutput(
    string SummaryText,
    string ModelName);

public sealed record AiKnowledgeArticleInput(
    string Id,
    string Title,
    string Topic,
    string Content);

public sealed record AiKnowledgeHistoryItem(
    string Role,
    string RedactedContent);

public sealed record AiKnowledgeAssistantInput(
    string RedactedQuestion,
    IReadOnlyList<AiKnowledgeHistoryItem> History,
    IReadOnlyList<AiKnowledgeArticleInput> RetrievedArticles);

public sealed record AiKnowledgeAssistantOutput(
    string Answer,
    bool CanAnswer,
    bool SuggestCreateTicket,
    IReadOnlyList<string> CitedArticleIds,
    string ModelName);

public sealed record AiAssignmentCandidateInput(
    string CandidateKey,
    int OpenWorkloadCount);

public sealed record AiAssignmentRecommendationInput(
    string CategoryName,
    string SubCategoryName,
    TicketPriority Priority,
    string RedactedTitle,
    string RedactedDescription,
    IReadOnlyList<AiAssignmentCandidateInput> Candidates);

public sealed record AiAssignmentRankedCandidateOutput(
    string CandidateKey,
    int Rank,
    string Explanation);

public sealed record AiAssignmentRecommendationOutput(
    IReadOnlyList<AiAssignmentRankedCandidateOutput> Recommendations,
    string ModelName);

/// <summary>
/// Replaceable external AI provider abstraction for priority recommendation, ticket summarization, knowledge assistance, and assignment recommendation.
/// </summary>
public interface IAiProvider
{
    Task<AiPriorityRecommendationOutput> RecommendPriorityAsync(
        AiPriorityRecommendationInput input,
        CancellationToken cancellationToken = default);

    Task<AiTicketSummaryOutput> SummarizeTicketAsync(
        AiTicketSummaryInput input,
        CancellationToken cancellationToken = default);

    Task<AiKnowledgeAssistantOutput> AnswerKnowledgeQuestionAsync(
        AiKnowledgeAssistantInput input,
        CancellationToken cancellationToken = default);

    Task<AiAssignmentRecommendationOutput> RecommendAssigneesAsync(
        AiAssignmentRecommendationInput input,
        CancellationToken cancellationToken = default);
}
