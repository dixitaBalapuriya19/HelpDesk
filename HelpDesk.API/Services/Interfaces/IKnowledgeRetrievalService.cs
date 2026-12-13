using HelpDesk.API.Services.Knowledge;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Retrieves relevant curated HelpDesk knowledge articles without accessing private ticket or employee records.
/// </summary>
public interface IKnowledgeRetrievalService
{
    IReadOnlyList<KnowledgeArticle> RetrieveRelevantArticles(
        string question,
        IReadOnlyList<string>? recentUserQuestions = null,
        int maxResults = 3);
}
