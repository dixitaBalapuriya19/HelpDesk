using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Assignments;

/// <summary>
/// Safe representation of a ticket assignment history record.
/// </summary>
public sealed class TicketAssignmentHistoryDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public Guid? PreviousAssigneeId { get; init; }

    public string? PreviousAssigneeName { get; init; }

    public Guid? NewAssigneeId { get; init; }

    public string? NewAssigneeName { get; init; }

    public Guid? AssignedByUserId { get; init; }

    public string? AssignedByName { get; init; }

    public AssignmentSource AssignmentSource { get; init; }

    public string? AssignmentReason { get; init; }

    public DateTimeOffset AssignedAtUtc { get; init; }
}
