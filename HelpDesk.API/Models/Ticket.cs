using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents a helpdesk support ticket.
/// </summary>
public class Ticket
{
    public Guid Id { get; set; }

    [Required]
    public string TicketNumber { get; set; } = string.Empty;

    [Required]
    public string Title { get; set; } = string.Empty;

    [Required]
    public string Description { get; set; } = string.Empty;

    public Guid RequesterId { get; set; }

    public Guid SubCategoryId { get; set; }

    public TicketPriority Priority { get; set; }

    public TicketStatus Status { get; set; }

    public Guid? AssignedToId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public DateTimeOffset? ResolvedAtUtc { get; set; }

    /// <summary>When the assignee last received an inactivity reminder. Used to prevent duplicate reminders.</summary>
    public DateTimeOffset? LastAssigneeReminderAtUtc { get; set; }

    /// <summary>
    /// Reserved and currently unused. Requester reminders are intentionally not implemented: no ticket state
    /// identifies a required requester action, so nothing reads or writes this value. Do not treat it as a working
    /// reminder. It is kept because removing a mapped column requires a migration.
    /// </summary>
    public DateTimeOffset? LastRequesterReminderAtUtc { get; set; }

    public ApplicationUser Requester { get; set; } = null!;

    public ApplicationUser? AssignedTo { get; set; }

    public SubCategory SubCategory { get; set; } = null!;

    public ICollection<TicketComment> Comments { get; set; } = new List<TicketComment>();
}
