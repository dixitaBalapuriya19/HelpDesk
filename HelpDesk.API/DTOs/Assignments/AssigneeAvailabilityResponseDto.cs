namespace HelpDesk.API.DTOs.Assignments;

/// <summary>
/// Safe representation of an assignee's availability status.
/// </summary>
public sealed class AssigneeAvailabilityResponseDto
{
    public Guid AssigneeId { get; init; }

    public string AssigneeName { get; init; } = string.Empty;

    public bool IsAvailable { get; init; }

    public bool HasAvailabilityRecord { get; init; }

    public DateTimeOffset? UpdatedAtUtc { get; init; }
}
