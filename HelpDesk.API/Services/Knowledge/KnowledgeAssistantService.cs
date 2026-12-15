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
            _logger.LogInformation(
                "KnowledgeAssistant.Ask outcome=UnsupportedGuardBlocked reason=DirectPolicyMatch historyTurnCount={HistoryTurnCount}.",
                request.ConversationHistory?.Count ?? 0);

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
            _logger.LogInformation(
                "KnowledgeAssistant.Ask outcome=UnsupportedGuardBlocked reason=UnsupportedHistoryFollowUp historyTurnCount={HistoryTurnCount}.",
                recentRawUserQuestions.Count);

            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateFallbackResponse(UnsupportedPersonalOrPolicyAnswer));
        }

        var sanitizedHistory = SanitizeAndBoundHistory(request.ConversationHistory);
        var recentUserQuestions = sanitizedHistory
            .Where(h => h.Role == "user")
            .Select(h => h.RedactedContent)
            .ToList();

        var retrievedWithScores = _retrievalService.RetrieveRelevantArticlesWithScores(
            redactedQuestion,
            recentUserQuestions);

        if (retrievedWithScores.Count == 0)
        {
            _logger.LogInformation(
                "KnowledgeAssistant.Ask outcome=NoMatchingArticles retrievedCount=0 historyTurnCount={HistoryTurnCount}.",
                sanitizedHistory.Count);

            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateFallbackResponse(DefaultFallbackAnswer));
        }

        var retrievedArticles = retrievedWithScores.Select(r => r.Article).ToList();
        var retrievedSummary = string.Join(
            ", ",
            retrievedWithScores.Select(r => $"{r.Article.Id}:{r.Score}"));

        _logger.LogInformation(
            "KnowledgeAssistant.Ask retrievalSucceeded=true retrievedCount={RetrievedCount} retrievedArticles={RetrievedArticles} historyTurnCount={HistoryTurnCount}.",
            retrievedWithScores.Count,
            retrievedSummary,
            sanitizedHistory.Count);

        if (!_aiOptions.Enabled)
        {
            _logger.LogWarning("KnowledgeAssistant.Ask outcome=AiDisabled reason=AiOptionsDisabled.");

            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateRetrievalOnlyResponse(retrievedArticles));
        }

        if (!_aiOptions.TryValidate(out var validationError))
        {
            _logger.LogWarning(
                "KnowledgeAssistant.Ask outcome=InvalidAiConfiguration validationCategory={ValidationCategory}.",
                ClassifyConfigurationValidationError(validationError));

            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateRetrievalOnlyResponse(retrievedArticles));
        }

        var providerInput = new AiKnowledgeAssistantInput(
            redactedQuestion,
            sanitizedHistory,
            retrievedArticles
                .Select(a => new AiKnowledgeArticleInput(a.Id, a.Title, a.Topic, a.Content))
                .ToList());

        try
        {
            _logger.LogInformation(
                "KnowledgeAssistant.Ask outcome=ProviderInvocationStarted provider={Provider} model={Model} articleCount={ArticleCount} historyTurnCount={HistoryTurnCount}.",
                _aiOptions.Provider,
                _aiOptions.Model,
                retrievedArticles.Count,
                sanitizedHistory.Count);

            var output = await _aiProvider.AnswerKnowledgeQuestionAsync(providerInput, cancellationToken);
            var articleLookup = retrievedArticles.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);

            var rawCitationCount = output.CitedArticleIds?.Count ?? 0;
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
            var responseModel = string.IsNullOrWhiteSpace(output.ModelName) ? _aiOptions.Model : output.ModelName;
            if (string.IsNullOrWhiteSpace(answerText))
            {
                _logger.LogWarning(
                    "KnowledgeAssistant.Ask outcome=ProviderResponseEmpty provider={Provider} model={Model} returnedCanAnswer={CanAnswer} rawCitationCount={RawCitationCount}.",
                    _aiOptions.Provider,
                    responseModel,
                    output.CanAnswer,
                    rawCitationCount);

                return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                    CreateRetrievalOnlyResponse(retrievedArticles));
            }

            // Enforce grounding: an answer claiming CanAnswer=true must cite at least one retrieved article.
            if (output.CanAnswer && validCitations.Count == 0)
            {
                _logger.LogWarning(
                    "KnowledgeAssistant.Ask outcome=GroundingValidationRejected provider={Provider} model={Model} returnedCanAnswer={CanAnswer} rawCitationCount={RawCitationCount} validCitationCount=0.",
                    _aiOptions.Provider,
                    responseModel,
                    output.CanAnswer,
                    rawCitationCount);

                return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                    CreateFallbackResponse(DefaultFallbackAnswer));
            }

            var suggestCreateTicket = output.SuggestCreateTicket || !output.CanAnswer;
            _logger.LogInformation(
                "KnowledgeAssistant.Ask outcome=ProviderInvocationSucceeded provider={Provider} model={Model} canAnswer={CanAnswer} validCitationCount={ValidCitationCount} suggestCreateTicket={SuggestCreateTicket}.",
                _aiOptions.Provider,
                responseModel,
                output.CanAnswer,
                validCitations.Count,
                suggestCreateTicket);

            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(new KnowledgeAssistantResponseDto
            {
                Answer = answerText,
                CanAnswer = output.CanAnswer,
                SuggestCreateTicket = suggestCreateTicket,
                Citations = validCitations
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            int? httpStatusCode = ex is HttpRequestException httpEx && httpEx.StatusCode.HasValue
                ? (int)httpEx.StatusCode.Value
                : null;

            _logger.LogWarning(
                "KnowledgeAssistant.Ask outcome=ProviderInvocationFailed provider={Provider} model={Model} exceptionType={ExceptionType} httpStatusCode={HttpStatusCode}.",
                _aiOptions.Provider,
                _aiOptions.Model,
                ex.GetType().Name,
                httpStatusCode);

            return TicketOperationResult<KnowledgeAssistantResponseDto>.Success(
                CreateRetrievalOnlyResponse(retrievedArticles));
        }
    }

    private static string ClassifyConfigurationValidationError(string? validationError)
    {
        if (string.IsNullOrWhiteSpace(validationError))
        {
            return "InvalidConfiguration";
        }

        if (validationError.Contains("ApiKey", StringComparison.OrdinalIgnoreCase))
        {
            return "MissingApiKey";
        }
        if (validationError.Contains("BaseUrl", StringComparison.OrdinalIgnoreCase))
        {
            return "InvalidBaseUrl";
        }
        if (validationError.Contains("Provider", StringComparison.OrdinalIgnoreCase))
        {
            return "MissingProvider";
        }
        if (validationError.Contains("Model", StringComparison.OrdinalIgnoreCase))
        {
            return "MissingModel";
        }
        if (validationError.Contains("TimeoutMs", StringComparison.OrdinalIgnoreCase))
        {
            return "InvalidTimeoutMs";
        }
        if (validationError.Contains("MaxRetries", StringComparison.OrdinalIgnoreCase))
        {
            return "InvalidMaxRetries";
        }
        if (validationError.Contains("Retry", StringComparison.OrdinalIgnoreCase))
        {
            return "InvalidRetryDelay";
        }

        return "InvalidConfiguration";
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

    /// <summary>
    /// Used when the AI provider is disabled, misconfigured, failing or returns nothing: answers directly
    /// from the best-matching verified article instead of discarding the retrieval result.
    /// </summary>
    private static KnowledgeAssistantResponseDto CreateRetrievalOnlyResponse(IReadOnlyList<KnowledgeArticle> retrievedArticles)
    {
        var article = retrievedArticles[0];
        return new KnowledgeAssistantResponseDto
        {
            Answer = $"Here is what the HelpDesk guide says about \"{article.Title}\":\n\n{article.Content}\n\n" +
                     "If this does not resolve your question, please create a support ticket.",
            CanAnswer = false,
            SuggestCreateTicket = true,
            Citations =
            [
                new KnowledgeCitationDto
                {
                    ArticleId = article.Id,
                    Title = article.Title,
                    Topic = article.Topic
                }
            ]
        };
    }

    private static KnowledgeAssistantResponseDto CreateFallbackResponse(string message) => new()
    {
        Answer = message,
        CanAnswer = false,
        SuggestCreateTicket = true,
        Citations = []
    };
}
