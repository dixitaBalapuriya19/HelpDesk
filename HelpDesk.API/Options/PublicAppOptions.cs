using System.Net;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Options;

/// <summary>
/// Public address of the web app. Used to build links in emails (for example, password reset).
/// </summary>
public sealed class PublicAppOptions
{
    public const string SectionName = "PublicApp";

    /// <summary>The web app origin, for example https://your-app.vercel.app. Must be HTTPS except for localhost.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Returns true when the base URL is safe to put in emails: empty (not configured), or an absolute URL that is
    /// https://, or http:// on a loopback host only (localhost, 127.0.0.1, ::1). Credentials, query strings and
    /// fragments are rejected. The error text built from this check never includes the configured value.
    /// </summary>
    /// <summary>
    /// Checks the base URL in the context of the email setting. When email is enabled, reset links are sent, so the
    /// base URL must be configured. When email is disabled, an empty base URL is valid.
    /// Error text names the setting only; it never includes the configured value.
    /// </summary>
    public bool TryValidate(bool emailEnabled, out string? errorMessage)
    {
        var value = BaseUrl?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            errorMessage = emailEnabled
                ? $"Configuration value '{SectionName}:BaseUrl' is required when 'Email:Enabled' is true."
                : null;
            return !emailEnabled;
        }

        if (!IsAllowedBaseUrl(value))
        {
            errorMessage =
                $"Configuration value '{SectionName}:BaseUrl' must be an https:// URL. http:// is allowed only for localhost, and the URL must not contain credentials, a query string or a fragment.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    public static bool IsAllowedBaseUrl(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        if (string.IsNullOrEmpty(uri.Host))
        {
            return false;
        }

        return uri.Scheme switch
        {
            "https" => true,
            "http" => IsLoopbackHost(uri.Host),
            _ => false
        };
    }

    private static bool IsLoopbackHost(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Uri.Host reports IPv6 literals in brackets, for example [::1].
        var literal = host.Trim('[', ']');
        return IPAddress.TryParse(literal, out var address) && IPAddress.IsLoopback(address);
    }
}

/// <summary>
/// Validates <see cref="PublicAppOptions"/> at startup. The base URL is required only when email is enabled.
/// </summary>
public sealed class PublicAppOptionsValidator : IValidateOptions<PublicAppOptions>
{
    private readonly IOptions<EmailOptions> _emailOptions;

    public PublicAppOptionsValidator(IOptions<EmailOptions> emailOptions)
    {
        _emailOptions = emailOptions;
    }

    public ValidateOptionsResult Validate(string? name, PublicAppOptions options) =>
        options.TryValidate(_emailOptions.Value.Enabled, out var errorMessage)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errorMessage ?? "Invalid PublicApp configuration.");
}
