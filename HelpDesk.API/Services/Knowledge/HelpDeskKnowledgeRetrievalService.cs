using System.Text.RegularExpressions;
using HelpDesk.API.Services.Interfaces;

namespace HelpDesk.API.Services.Knowledge;

/// <summary>
/// Deterministic keyword-based retrieval over the static HelpDeskKnowledgeBase.
/// </summary>
public sealed partial class HelpDeskKnowledgeRetrievalService : IKnowledgeRetrievalService
{
    private const int MinRelevanceScore = 4;

    private static readonly HashSet<string> FollowUpCues = new(StringComparer.OrdinalIgnoreCase)
    {
        "it", "that", "this", "those", "these", "they", "them", "above", "formats", "types", "size", "limit"
    };

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "can", "do", "does", "for",
        "from", "how", "i", "in", "is", "it", "me", "my", "of", "on", "or", "should",
        "the", "to", "what", "when", "where", "which", "who", "will", "with", "you", "your"
    };

    [GeneratedRegex(@"[a-zA-Z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    public IReadOnlyList<KnowledgeArticle> RetrieveRelevantArticles(
        string question,
        IReadOnlyList<string>? recentUserQuestions = null,
        int maxResults = 3) =>
        RetrieveRelevantArticlesWithScores(question, recentUserQuestions, maxResults)
            .Select(x => x.Article)
            .ToList();

    public IReadOnlyList<RetrievedKnowledgeArticle> RetrieveRelevantArticlesWithScores(
        string question,
        IReadOnlyList<string>? recentUserQuestions = null,
        int maxResults = 3)
    {
        if (string.IsNullOrWhiteSpace(question) || maxResults <= 0)
        {
            return [];
        }

        var rawTokens = ExtractAllWords(question);
        var primaryTokens = ExtractTokens(question);
        if (primaryTokens.Count == 0)
        {
            return [];
        }

        var combinedTokens = new HashSet<string>(primaryTokens, StringComparer.OrdinalIgnoreCase);
        var hasFollowUpCue = rawTokens.Any(t => FollowUpCues.Contains(t));

        // Only inherit recent user turns when the current short question contains a follow-up cue or primary overlap.
        if (primaryTokens.Count <= 4 && hasFollowUpCue && recentUserQuestions is { Count: > 0 })
        {
            foreach (var prior in recentUserQuestions)
            {
                foreach (var token in ExtractTokens(prior))
                {
                    combinedTokens.Add(token);
                }
            }
        }

        var scored = new List<RetrievedKnowledgeArticle>();
        foreach (var article in HelpDeskKnowledgeBase.Articles)
        {
            var score = ScoreArticle(article, primaryTokens, combinedTokens, hasFollowUpCue);
            if (score >= MinRelevanceScore)
            {
                scored.Add(new RetrievedKnowledgeArticle(article, score));
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .Take(maxResults)
            .ToList();
    }

    private static int ScoreArticle(
        KnowledgeArticle article,
        HashSet<string> primaryTokens,
        HashSet<string> combinedTokens,
        bool hasFollowUpCue)
    {
        var score = 0;
        var primaryHits = 0;
        var titleTokens = ExtractTokens(article.Title);
        var topicTokens = ExtractTokens(article.Topic);
        var keywordSet = new HashSet<string>(article.Keywords, StringComparer.OrdinalIgnoreCase);

        foreach (var token in combinedTokens)
        {
            var isPrimary = primaryTokens.Contains(token);
            var weight = isPrimary ? 2 : 1;
            var matched = false;

            if (keywordSet.Contains(token))
            {
                score += 2 * weight;
                matched = true;
            }
            if (titleTokens.Contains(token) || topicTokens.Contains(token))
            {
                score += weight;
                matched = true;
            }

            if (matched && isPrimary)
            {
                primaryHits++;
            }
        }

        if (primaryHits == 0 && !hasFollowUpCue)
        {
            return 0;
        }

        return score;
    }

    private static HashSet<string> ExtractAllWords(string text)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in TokenRegex().Matches(text))
        {
            words.Add(match.Value.Trim());
        }
        return words;
    }

    private static HashSet<string> ExtractTokens(string text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in TokenRegex().Matches(text))
        {
            var token = match.Value.Trim();
            if (token.Length >= 2 && !StopWords.Contains(token))
            {
                tokens.Add(token);
            }
        }
        return tokens;
    }
}
