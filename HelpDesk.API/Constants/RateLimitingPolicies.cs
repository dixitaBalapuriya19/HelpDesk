namespace HelpDesk.API.Constants;

/// <summary>
/// Canonical ASP.NET Core rate-limiting policy names.
/// </summary>
public static class RateLimitingPolicies
{
    public const string Login = "login";
    public const string Ai = "ai";
    public const string Upload = "upload";
    public const string Write = "write";
    public const string AiWrite = "ai-write";
    public const string Reports = "reports";
}
