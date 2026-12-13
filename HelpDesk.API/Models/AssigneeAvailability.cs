namespace HelpDesk.API.Models;

/// <summary>
/// Tracks whether an assignee is currently available to receive ticket assignments.
/// </summary>
public class AssigneeAvailability
{
    public Guid Id { get; set; }

    public Guid AssigneeId { get; set; }

    public bool IsAvailable { get; set; } = true;

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public ApplicationUser Assignee { get; set; } = null!;
}
