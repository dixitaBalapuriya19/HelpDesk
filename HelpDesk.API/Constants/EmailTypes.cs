namespace HelpDesk.API.Constants;

/// <summary>
/// Defines canonical outbound email event identifiers (within the 50-character database limit).
/// </summary>
public static class EmailTypes
{
    public const string TicketCreated = "TicketCreated";
    public const string TicketAssigned = "TicketAssigned";
    public const string TicketReassigned = "TicketReassigned";
    public const string TicketUnassigned = "TicketUnassigned";
    public const string TicketStatusChanged = "TicketStatusChanged";
    public const string PublicCommentAdded = "PublicCommentAdded";
    public const string ApprovalRequested = "ApprovalRequested";
    public const string ApprovalApproved = "ApprovalApproved";
    public const string ApprovalRejected = "ApprovalRejected";
    public const string AccountCreated = "AccountCreated";
    public const string UserRolesChanged = "UserRolesChanged";
    public const string AccountActivated = "AccountActivated";
    public const string AccountDeactivated = "AccountDeactivated";

    private static readonly Dictionary<string, string> CanonicalLookup = new(StringComparer.OrdinalIgnoreCase)
    {
        [TicketCreated] = TicketCreated,
        [TicketAssigned] = TicketAssigned,
        [TicketReassigned] = TicketReassigned,
        [TicketUnassigned] = TicketUnassigned,
        [TicketStatusChanged] = TicketStatusChanged,
        [PublicCommentAdded] = PublicCommentAdded,
        [ApprovalRequested] = ApprovalRequested,
        [ApprovalApproved] = ApprovalApproved,
        [ApprovalRejected] = ApprovalRejected,
        [AccountCreated] = AccountCreated,
        [UserRolesChanged] = UserRolesChanged,
        [AccountActivated] = AccountActivated,
        [AccountDeactivated] = AccountDeactivated
    };

    /// <summary>
    /// Validates and resolves an email type filter value to its canonical constant.
    /// </summary>
    public static bool TryNormalize(string? value, out string canonicalEmailType)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            canonicalEmailType = string.Empty;
            return false;
        }

        return CanonicalLookup.TryGetValue(value.Trim(), out canonicalEmailType!);
    }
}
