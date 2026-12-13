namespace HelpDesk.API.Services.Helpers;

/// <summary>
/// Wraps post-commit email execution so unexpected dispatch exceptions cannot affect committed business operations.
/// </summary>
internal static class PostCommitEmailDispatcher
{
    public static async Task TryExecuteAsync(
        Func<Task> dispatchEmailAsync,
        ILogger logger,
        string emailEventName,
        Guid entityId)
    {
        try
        {
            await dispatchEmailAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                "Post-commit {EmailEventName} email dispatch failed safely with {ExceptionType} for entity {EntityId}.",
                emailEventName,
                ex.GetType().Name,
                entityId);
        }
    }
}
