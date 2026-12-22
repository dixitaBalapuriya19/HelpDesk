using Microsoft.AspNetCore.Http;

namespace HelpDesk.API.Constants;

/// <summary>
/// Endpoints a user may still call while they are required to change a temporary password.
/// </summary>
public static class PasswordChangeRules
{
    public const string ChangePasswordPath = "/api/auth/change-password";
    public const string MePath = "/api/auth/me";
    public const string LogoutPath = "/api/auth/logout";

    /// <summary>Returns true when the request path is allowed before the password is changed.</summary>
    public static bool IsExemptPath(PathString path)
    {
        return path.Equals(ChangePasswordPath, StringComparison.OrdinalIgnoreCase) ||
               path.Equals(MePath, StringComparison.OrdinalIgnoreCase) ||
               path.Equals(LogoutPath, StringComparison.OrdinalIgnoreCase);
    }
}
