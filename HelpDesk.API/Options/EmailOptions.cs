using System.Net.Mail;
using MailKit.Security;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Options;

/// <summary>
/// Strongly typed SMTP and email delivery configuration.
/// Credentials must be supplied via User Secrets or environment variables, never in source control.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";
    public const int DefaultPort = 587;
    public const int DefaultTimeoutMs = 10_000;
    public const int MaxSupportedTimeoutMs = 60_000;
    public const int DefaultMaxRetries = 2;
    public const int MaxSupportedRetries = 5;
    public const int DefaultRetryDelayMs = 500;
    public const int MaxSupportedRetryDelayMs = 10_000;

    public bool Enabled { get; set; }

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = DefaultPort;

    public SecureSocketOptions SecureSocketOptions { get; set; } = SecureSocketOptions.StartTls;

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = "HelpDesk Support";

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

    public int MaxRetries { get; set; } = DefaultMaxRetries;

    public int RetryDelayMs { get; set; } = DefaultRetryDelayMs;

    /// <summary>
    /// Validates all required email and SMTP settings without exposing secret values.
    /// When email is disabled, external host and credential fields are not required.
    /// </summary>
    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Host))
        {
            throw new InvalidOperationException($"Missing required configuration value: '{SectionName}:Host'.");
        }

        if (Port is < 1 or > 65_535)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:Port' must be between 1 and 65535.");
        }

        if (!Enum.IsDefined(SecureSocketOptions))
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:SecureSocketOptions' is invalid.");
        }

        if (string.IsNullOrWhiteSpace(FromAddress) || !MailAddress.TryCreate(FromAddress.Trim(), out _))
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:FromAddress' must be a valid email address.");
        }

        if (string.IsNullOrWhiteSpace(FromName))
        {
            throw new InvalidOperationException($"Missing required configuration value: '{SectionName}:FromName'.");
        }

        if (string.IsNullOrWhiteSpace(Username))
        {
            throw new InvalidOperationException($"Missing required configuration value: '{SectionName}:Username'.");
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            throw new InvalidOperationException($"Missing required configuration value: '{SectionName}:Password'.");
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

        if (RetryDelayMs is < 0 or > MaxSupportedRetryDelayMs)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:RetryDelayMs' must be between 0 and {MaxSupportedRetryDelayMs}.");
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
/// Validates <see cref="EmailOptions"/> via ASP.NET Core options validation while preserving specific failure reasons.
/// </summary>
public sealed class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options) =>
        options.TryValidate(out var errorMessage)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errorMessage ?? "Invalid email SMTP configuration.");
}
