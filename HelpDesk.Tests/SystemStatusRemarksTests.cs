using HelpDesk.API.Constants;
using Xunit;

namespace HelpDesk.Tests;

public sealed class SystemStatusRemarksTests
{
    /// <summary>
    /// Stored history is matched against these exact strings to decide what a requester may read.
    /// Treat the list as append-only: retiring or rewording a sentence hides it on existing tickets.
    /// </summary>
    [Fact]
    public void TheSystemSentences_AreUnchanged_AndComplete()
    {
        string[] expected =
        [
            "Status automatically updated to WaitingForApproval upon approval request creation.",
            "Approval request approved.",
            "Approval request rejected.",
            "Ticket reopened by requester.",
            "Ticket returned to In Progress upon requester reopening."
        ];

        Assert.Equal(expected.Order(), SystemStatusRemarks.All.Order());
        Assert.Equal(expected.Length, SystemStatusRemarks.All.Distinct(StringComparer.Ordinal).Count());
    }
}
