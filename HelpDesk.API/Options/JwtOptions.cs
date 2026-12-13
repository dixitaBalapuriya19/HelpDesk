namespace HelpDesk.API.Options;

/// <summary>
/// Strongly typed JWT authentication and token generation configuration.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinimumSigningKeyBytes = 32;

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; }

    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Validates all JWT settings and returns the decoded signing key bytes without exposing secrets.
    /// </summary>
    public byte[] ValidateAndDecodeKey()
    {
        if (string.IsNullOrWhiteSpace(Issuer))
        {
            throw new InvalidOperationException("Missing required configuration value: 'Jwt:Issuer'.");
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            throw new InvalidOperationException("Missing required configuration value: 'Jwt:Audience'.");
        }

        if (AccessTokenMinutes <= 0)
        {
            throw new InvalidOperationException("Configuration value 'Jwt:AccessTokenMinutes' must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(Key))
        {
            throw new InvalidOperationException("Missing required configuration value: 'Jwt:Key'.");
        }

        byte[] signingKeyBytes;
        try
        {
            signingKeyBytes = Convert.FromBase64String(Key);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("Configuration value 'Jwt:Key' is not a valid Base64 string.", ex);
        }

        if (signingKeyBytes.Length < MinimumSigningKeyBytes)
        {
            throw new InvalidOperationException($"Configuration value 'Jwt:Key' must decode to at least {MinimumSigningKeyBytes} bytes.");
        }

        return signingKeyBytes;
    }

    public bool TryValidate(out string? errorMessage)
    {
        try
        {
            ValidateAndDecodeKey();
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
