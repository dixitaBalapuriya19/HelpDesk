using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Assignments;

/// <summary>
/// Safe representation of the outcome of a ticket assignment or unassignment operation.
/// </summary>
public sealed class TicketAssignmentResponseDto
{
    public Guid TicketId { get; init; }

    public string TicketNumber { get; init; } = string.Empty;

    public Guid? AssignedToId { get; init; }

    public string? AssigneeName { get; init; }

    public bool AssignmentChanged { get; init; }

    public AssignmentSource? AssignmentSource { get; init; }

    public string? AssignmentReason { get; init; }

    public DateTimeOffset? AssignedAtUtc { get; init; }
}
