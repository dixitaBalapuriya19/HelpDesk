using System.Text.RegularExpressions;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Services.Knowledge;

/// <summary>
/// Retrieval-grounded knowledge assistant that answers verified HelpDesk usage questions without accessing private records.
/// </summary>
public sealed partial class KnowledgeAssistantService : IKnowledgeAssistantService
{
    private const string DefaultFallbackAnswer =
        "I couldn't find a verified HelpDesk guide covering that specific question, and I cannot access personal payroll, bank, tax, or company policy records. " +
        "Please create a support ticket under the appropriate Finance & Payroll subcategory for assistance.";

    private const string UnsupportedPersonalOrPolicyAnswer =
        "I cannot access personal salary, bank, or tax records, and I cannot confirm company-specific HR policies, salary payment dates, reimbursement limits, or statutory tax rules. " +
        "Please raise a support ticket under the relevant Finance & Payroll subcategory so the support team can assist you.";

    private readonly IKnowledgeRetrievalService _retrievalService;
    private readonly IAiProvider _aiProvider;
    private readonly AiOptions _aiOptions;
    private readonly ILogger<KnowledgeAssistantService> _logger;

    [GeneratedRegex(
        @"\b(?:what\s+about|how\s+about|tell\s+me\s+more|and\s+(?:for|about)|does\s+(?:it|that|this)|is\s+(?:it|that|this)|for\s+(?:that|this|it)|about\s+(?:that|this|it)|(?:it|that|those|these|they|them|above)(?!\s+(?:ticket|page|form|screen|portal)))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 250)]
    private static partial Regex ContextualFollowUpRegex();

    [GeneratedRegex(
        @"\b(" +
        @"my\s+(?:\w+\s+){0,2}(?:salary|payslip|pay\s*slip|net\s+pay|gross\s+pay|ctc|compensation|bank\s+account|account\s+number|tax|reimbursement\s+status|pf|provident\s+fund|gratuity|leave\s+balance)" +
        @"|has\s+my\s+(?:\w+\s+){0,2}(?:salary|reimbursement|claim|bonus|tax)" +
        @"|when\s+(?:will|do)\s+i\s+(?:get\s+paid|receive\s+(?:my\s+)?salary)" +
        @"|calculate\s+(?:my\s+)?(?:\w+\s+){0,2}(?:tax|tds|salary|gratuity|pf)" +
        @"|pay\s*day" +
        @"|salary\s+(?:payment\s+)?dates?" +
        @"|reimbursement\s+(?:limits?|caps?|rules?|eligibility|polic(?:y|ies)|ceilings?)" +
        @"|(?:maximum|max)\s+reimbursement" +
        @"|am\s+i\s+eligible\s+for\s+(?:\w+\s+){0,2}reimbursement" +
        @"|tax\s+slabs?" +
        @"|tds\s+(?:rates?|deductions?|rules?)" +
        @"|income\s+tax\s+(?:rates?|slabs?|rules?|deductions?)" +
        @"|tax\s+deduction\s+rules?" +
        @"|statutory\s+(?:rates?|percentages?|rules?|deductions?)" +
        @"|(?:pf|provident\s+fund|epf)\s+(?:deductions?|deduction\s+rules?|contribution\s+rates?|rates?|rules?|percentage)" +
        @"|notice\s+periods?" +
        @"|gratuity(?:\s+(?:rules?|polic(?:y|ies)|eligibility|calculation))?" +
        @"|hr\s+polic(?:y|ies)" +
        @"|leave\s+polic(?:y|ies)" +
        @"|bonus\s+(?:eligibility|polic(?:y|ies))" +
        @")\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 250)]
    private static partial Regex UnsupportedPersonalOrPolicyRegex();

    public KnowledgeAssistantService(
        IKnowledgeRetrievalService retrievalService,
        IAiProvider aiProvider,
        IOptions<AiOptions> aiOptions,
        ILogger<KnowledgeAssistantService> logger)
    {
        _retrievalService = retrievalService;
        _aiProvider = aiProvider;
        _aiOptions = aiOptions.Value;
        _logger = logger;
    }

    public async Task<TicketOperationResult<KnowledgeAssistantResponseDto>> AskAsync(
        AskKnowledgeAssistantRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var rawQuestion = request.Question?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawQuestion))
        {
            return TicketOperationResult<KnowledgeAssistantResponseDto>.BadRequest("Question is required.");
        }

        if (rawQuestion.Length > AskKnowledgeAssistantRequestDto.MaxQuestionLength)
        {
            return TicketOperationResult<KnowledgeAssistantResponseDto>.BadRequest(
                $"Question cannot exceed {AskKnowledgeAssistantRequestDto.MaxQuestionLength} characters.");
        }

        if (UnsupportedPersonalOrPolicyRegex().IsMatch(rawQuestion))
        {
            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateFallbackResponse(UnsupportedPersonalOrPolicyAnswer));
        }

        var redactedQuestion = AiRedactionHelper.Redact(
            rawQuestion,
            AskKnowledgeAssistantRequestDto.MaxQuestionLength);

        var recentRawUserQuestions = ExtractBoundedRawUserTurns(request.ConversationHistory);
        var hasUnsupportedHistory = recentRawUserQuestions.Any(q => UnsupportedPersonalOrPolicyRegex().IsMatch(q));
        if (hasUnsupportedHistory &&
            (IsContextualFollowUp(rawQuestion) || _retrievalService.RetrieveRelevantArticles(redactedQuestion, null).Count == 0))
        {
            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateFallbackResponse(UnsupportedPersonalOrPolicyAnswer));
        }

        var sanitizedHistory = SanitizeAndBoundHistory(request.ConversationHistory);
        var recentUserQuestions = sanitizedHistory
            .Where(h => h.Role == "user")
            .Select(h => h.RedactedContent)
            .ToList();

        var retrievedArticles = _retrievalService.RetrieveRelevantArticles(
            redactedQuestion,
            recentUserQuestions);

        if (retrievedArticles.Count == 0)
        {
            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateFallbackResponse(DefaultFallbackAnswer));
        }

        if (!_aiOptions.Enabled || !_aiOptions.TryValidate(out _))
        {
            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateFallbackResponse(DefaultFallbackAnswer));
        }

        var providerInput = new AiKnowledgeAssistantInput(
            redactedQuestion,
            sanitizedHistory,
            retrievedArticles
                .Select(a => new AiKnowledgeArticleInput(a.Id, a.Title, a.Topic, a.Content))
                .ToList());

        try
        {
            var output = await _aiProvider.AnswerKnowledgeQuestionAsync(providerInput, cancellationToken);
            var articleLookup = retrievedArticles.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);

            var validCitations = (output.CitedArticleIds ?? [])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(id => articleLookup.ContainsKey(id))
                .Select(id => articleLookup[id])
                .Select(article => new KnowledgeCitationDto
                {
                    ArticleId = article.Id,
                    Title = article.Title,
                    Topic = article.Topic
                })
                .ToList();

            var answerText = output.Answer?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(answerText))
            {
                return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                    CreateFallbackResponse(DefaultFallbackAnswer));
            }

            // Enforce grounding: an answer claiming CanAnswer=true must cite at least one retrieved article.
            if (output.CanAnswer && validCitations.Count == 0)
            {
                return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                    CreateFallbackResponse(DefaultFallbackAnswer));
            }

            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(new KnowledgeAssistantResponseDto
            {
                Answer = answerText,
                CanAnswer = output.CanAnswer,
                SuggestCreateTicket = output.SuggestCreateTicket || !output.CanAnswer,
                Citations = validCitations
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Knowledge assistant provider call failed with {ExceptionType}. Returning safe fallback.",
                ex.GetType().Name);

            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateFallbackResponse(DefaultFallbackAnswer));
        }
    }

    private static bool IsContextualFollowUp(string question)
    {
        var wordCount = question.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Length;
        return wordCount <= 10 && ContextualFollowUpRegex().IsMatch(question);
    }

    private static IReadOnlyList<string> ExtractBoundedRawUserTurns(
        IReadOnlyList<KnowledgeConversationTurnDto>? history)
    {
        if (history is null || history.Count == 0)
        {
            return [];
        }

        var validTurns = new List<(string Role, string Content)>();
        foreach (var turn in history)
        {
            if (turn is null || string.IsNullOrWhiteSpace(turn.Content))
            {
                continue;
            }

            var normalizedRole = turn.Role?.Trim().ToLowerInvariant();
            if (normalizedRole is not ("user" or "assistant"))
            {
                continue;
            }

            validTurns.Add((normalizedRole, turn.Content.Trim()));
        }

        if (validTurns.Count > AskKnowledgeAssistantRequestDto.MaxHistoryTurns)
        {
            validTurns = validTurns
                .Skip(validTurns.Count - AskKnowledgeAssistantRequestDto.MaxHistoryTurns)
                .ToList();
        }

        return validTurns
            .Where(t => t.Role == "user")
            .Select(t => t.Content)
            .ToList();
    }

    private static IReadOnlyList<AiKnowledgeHistoryItem> SanitizeAndBoundHistory(
        IReadOnlyList<KnowledgeConversationTurnDto>? history)
    {
        if (history is null || history.Count == 0)
        {
            return [];
        }

        var sanitized = new List<AiKnowledgeHistoryItem>();
        foreach (var turn in history)
        {
            if (turn is null || string.IsNullOrWhiteSpace(turn.Content))
            {
                continue;
            }

            var normalizedRole = turn.Role?.Trim().ToLowerInvariant();
            if (normalizedRole is not ("user" or "assistant"))
            {
                continue;
            }

            var redactedContent = AiRedactionHelper.Redact(
                turn.Content,
                AskKnowledgeAssistantRequestDto.MaxQuestionLength);

            if (!string.IsNullOrWhiteSpace(redactedContent))
            {
                sanitized.Add(new AiKnowledgeHistoryItem(normalizedRole, redactedContent));
            }
        }

        if (sanitized.Count <= AskKnowledgeAssistantRequestDto.MaxHistoryTurns)
        {
            return sanitized;
        }

        return sanitized
            .Skip(sanitized.Count - AskKnowledgeAssistantRequestDto.MaxHistoryTurns)
            .ToList();
    }

    private static KnowledgeAssistantResponseDto CreateFallbackResponse(string message) => new()
    {
        Answer = message,
        CanAnswer = false,
        SuggestCreateTicket = true,
        Citations = []
    };
}
