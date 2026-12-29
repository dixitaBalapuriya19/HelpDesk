using System.Collections.Frozen;

namespace HelpDesk.API.Constants;

/// <summary>
/// The status-history remarks the system writes itself. They are safe to show to a requester;
/// any other remark was typed by a person.
/// </summary>
public static class SystemStatusRemarks
{
    public const string ApprovalRequested = "Status automatically updated to WaitingForApproval upon approval request creation.";
    public const string ApprovalApproved = "Approval request approved.";
    public const string ApprovalRejected = "Approval request rejected.";
    public const string ReopenedByRequester = "Ticket reopened by requester.";
    public const string ReturnedToInProgress = "Ticket returned to In Progress upon requester reopening.";

    /// <summary>Append-only: rows already stored are matched against these exact strings.</summary>
    public static readonly IReadOnlySet<string> All = FrozenSet.ToFrozenSet(
        [ApprovalRequested, ApprovalApproved, ApprovalRejected, ReopenedByRequester, ReturnedToInProgress],
        StringComparer.Ordinal);
}
