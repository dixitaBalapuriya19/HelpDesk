using HelpDesk.API.Constants;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace HelpDesk.Tests;

/// <summary>
/// Verifies that sensitive ticket operations stage an audit entry, and that the summary text stays free of
/// free-form remarks (which can contain personal data).
/// </summary>
public sealed class AuditCoverageTests
{
    private const string SensitiveRemark = "Call me on the personal number 555-0101";

    private sealed class RecordingAuditService : IAuditService
    {
        public List<(string Area, string Action, string TargetId, string? TargetLabel, string Summary)> Entries { get; } = [];

        public void Record(string area, string action, string targetId, string? targetLabel, string summary) =>
            Entries.Add((area, action, targetId, targetLabel, summary));
    }

    private static Mock<INotificationService> PermissiveNotifications()
    {
        var mock = new Mock<INotificationService>();
        mock.Setup(n => n.StageTicketNotificationsAsync(
                It.IsAny<Guid>(),
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<bool>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        return mock;
    }

    [Fact]
    public async Task RequesterReopen_RecordsOneStatusAuditEntry_WithoutRemarkText()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "audit-req@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "audit-ass@example.com", AppRoles.Assignee);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.Resolved,
            assignedToId: assignee.Id);

        var audit = new RecordingAuditService();
        var service = new TicketStatusService(
            db,
            PermissiveNotifications().Object,
            new Mock<IEmailService>().Object,
            NullLogger<TicketStatusService>.Instance,
            audit);

        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened, Remarks = SensitiveRemark },
            requester.Id);

        Assert.True(result.Succeeded);

        var entry = Assert.Single(audit.Entries);
        Assert.Equal("Tickets", entry.Area);
        Assert.Equal("StatusChanged", entry.Action);
        Assert.Equal(ticket.Id.ToString(), entry.TargetId);
        Assert.Equal(ticket.TicketNumber, entry.TargetLabel);
        Assert.DoesNotContain(SensitiveRemark, entry.Summary);
        Assert.DoesNotContain("555-0101", entry.Summary);
    }

    [Fact]
    public async Task RejectedStatusChange_RecordsNoAuditEntry()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "audit-req2@example.com", AppRoles.Requester);
        var (_, subCategory) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCategory.Id,
            status: TicketStatus.New);

        var audit = new RecordingAuditService();
        var service = new TicketStatusService(
            db,
            PermissiveNotifications().Object,
            new Mock<IEmailService>().Object,
            NullLogger<TicketStatusService>.Instance,
            audit);

        // A requester cannot move a non-resolved ticket to Reopened: the change is rejected and must not be audited.
        var result = await service.UpdateTicketStatusAsync(
            ticket.Id,
            new UpdateTicketStatusRequestDto { NewStatus = TicketStatus.Reopened, Remarks = "ignored" },
            requester.Id);

        Assert.False(result.Succeeded);
        Assert.Empty(audit.Entries);
    }
}
