using HelpDesk.API.Services.Interfaces;

namespace HelpDesk.Tests.TestHelpers;

/// <summary>
/// Audit double for tests that exercise business logic and do not assert audit output.
/// </summary>
internal sealed class NoOpAuditService : IAuditService
{
    public void Record(string area, string action, string targetId, string? targetLabel, string summary)
    {
    }
}
