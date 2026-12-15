using Microsoft.Extensions.Options;

namespace HelpDesk.API.Options;

/// <summary>
/// Strongly typed configuration for external AI provider integration.
/// API keys must be supplied via User Secrets or environment variables, never in source control.
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";
    public const string DefaultProvider = "OpenAI";
    public const string DefaultOpenAiEndpoint = "https://api.openai.com/v1/chat/completions";
    public const string DefaultModel = "gpt-4o-mini";
    public const int DefaultTimeoutMs = 15_000;
    public const int MaxSupportedTimeoutMs = 90_000;
    public const int DefaultMaxRetries = 2;
    public const int MaxSupportedRetries = 3;
    public const int DefaultRetryBaseDelayMs = 500;
    public const int DefaultRetryMaxDelayMs = 5_000;
    public const int MaxSupportedRetryDelayMs = 30_000;

    public bool Enabled { get; set; }

    public string Provider { get; set; } = DefaultProvider;

    public string BaseUrl { get; set; } = string.Empty;

    public string Model { get; set; } = DefaultModel;

    public string ApiKey { get; set; } = string.Empty;

    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

    /// <summary>
    /// Number of retry attempts after the initial provider request (0 to <see cref="MaxSupportedRetries"/>).
    /// </summary>
    public int MaxRetries { get; set; } = DefaultMaxRetries;

    public int RetryBaseDelayMs { get; set; } = DefaultRetryBaseDelayMs;

    public int RetryMaxDelayMs { get; set; } = DefaultRetryMaxDelayMs;

    public string ResolveEndpointUrl()
    {
        if (!string.IsNullOrWhiteSpace(BaseUrl))
        {
            return BaseUrl.Trim();
        }

        return DefaultOpenAiEndpoint;
    }

    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Provider))
        {
            throw new InvalidOperationException($"Missing required configuration value: '{SectionName}:Provider'.");
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            throw new InvalidOperationException($"Missing required configuration value: '{SectionName}:Model'.");
        }

        var endpoint = ResolveEndpointUrl();
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:BaseUrl' must be an HTTPS URL (or HTTP loopback for local development).");
        }

        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            throw new InvalidOperationException($"Missing required configuration value: '{SectionName}:ApiKey'.");
        }

        if (TimeoutMs is < 1_000 or > MaxSupportedTimeoutMs)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:TimeoutMs' must be between 1000 and {MaxSupportedTimeoutMs}.");
        }

        if (MaxRetries is < 0 or > MaxSupportedRetries)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:MaxRetries' must be between 0 and {MaxSupportedRetries}.");
        }

        if (RetryBaseDelayMs is < 0 or > MaxSupportedRetryDelayMs)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:RetryBaseDelayMs' must be between 0 and {MaxSupportedRetryDelayMs}.");
        }

        if (RetryMaxDelayMs is < 0 or > MaxSupportedRetryDelayMs)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:RetryMaxDelayMs' must be between 0 and {MaxSupportedRetryDelayMs}.");
        }

        if (RetryMaxDelayMs < RetryBaseDelayMs)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:RetryMaxDelayMs' cannot be less than '{SectionName}:RetryBaseDelayMs'.");
        }
    }

    public bool TryValidate(out string? errorMessage)
    {
        try
        {
            Validate();
            errorMessage = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }
}

/// <summary>
/// Validates <see cref="AiOptions"/> at startup without exposing secret API keys.
/// </summary>
public sealed class AiOptionsValidator : IValidateOptions<AiOptions>
{
    public ValidateOptionsResult Validate(string? name, AiOptions options) =>
        options.TryValidate(out var errorMessage)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errorMessage ?? "Invalid AI provider configuration.");
}
