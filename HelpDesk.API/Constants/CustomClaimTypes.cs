namespace HelpDesk.API.Constants;

/// <summary>
/// Custom JWT claim names used for authentication and token validation.
/// </summary>
public static class CustomClaimTypes
{
    public const string SecurityStamp = "security_stamp";

    /// <summary>Set to "true" on a principal whose user must change a temporary password first.</summary>
    public const string MustChangePassword = "must_change_password";
}
