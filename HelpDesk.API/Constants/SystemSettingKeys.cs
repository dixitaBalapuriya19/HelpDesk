namespace HelpDesk.API.Constants;

/// <summary>
/// Defines canonical keys and defaults for non-secret configuration stored in SystemSettings.
/// </summary>
public static class SystemSettingKeys
{
    public const string ReimbursementApprovalThreshold = "ReimbursementApprovalThreshold";
    public const decimal DefaultReimbursementApprovalThreshold = 10000.00m;
}
