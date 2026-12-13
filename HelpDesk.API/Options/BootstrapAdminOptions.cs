namespace HelpDesk.API.Options;

/// <summary>
/// Configuration values for provisioning the initial bootstrap Admin account at startup.
/// Values must be supplied via User Secrets or environment variables, never committed to source control.
/// </summary>
public sealed class BootstrapAdminOptions
{
    public const string SectionName = "BootstrapAdmin";

    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;
}
