using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Ai;

/// <summary>
/// Represents a single bounded turn in the employee's current knowledge assistant conversation.
/// </summary>
public sealed class KnowledgeConversationTurnDto
{
    [Required]
    [MaxLength(20)]
    public string Role { get; set; } = string.Empty;

    [Required]
    [MaxLength(1000)]
    public string Content { get; set; } = string.Empty;
}

/// <summary>
/// Request payload for asking the Employee Support Knowledge Assistant a question.
/// </summary>
public sealed class AskKnowledgeAssistantRequestDto
{
    public const int MaxQuestionLength = 1000;
    public const int MaxHistoryTurns = 6;

    [Required]
    [MaxLength(MaxQuestionLength)]
    public string Question { get; set; } = string.Empty;

    public IReadOnlyList<KnowledgeConversationTurnDto>? ConversationHistory { get; set; }
}

/// <summary>
/// Verified knowledge article reference cited in an assistant response.
/// </summary>
public sealed class KnowledgeCitationDto
{
    public string ArticleId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Topic { get; set; } = string.Empty;
}

/// <summary>
/// Structured response returned by the Employee Support Knowledge Assistant.
/// </summary>
public sealed class KnowledgeAssistantResponseDto
{
    public string Answer { get; set; } = string.Empty;

    public bool CanAnswer { get; set; }

    public bool SuggestCreateTicket { get; set; }

    public IReadOnlyList<KnowledgeCitationDto> Citations { get; set; } = [];
}
