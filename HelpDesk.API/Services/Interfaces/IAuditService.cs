namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Records administrative changes in the audit trail. Entries are added to the caller's DbContext,
/// so they commit or roll back together with the change they describe.
/// </summary>
public interface IAuditService
{
    /// <summary>
    /// Stages an audit entry. The caller's SaveChanges commits it. Summary text must never contain secrets.
    /// </summary>
    void Record(string area, string action, string targetId, string? targetLabel, string summary);
}
