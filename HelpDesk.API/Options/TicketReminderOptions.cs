using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.Options;

/// <summary>
/// Controls inactivity reminders for tickets awaiting action and for approvals still pending a decision.
/// </summary>
public sealed class TicketReminderOptions
{
    public const string SectionName = "TicketReminders";

    /// <summary>Turns the background reminder worker on or off.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often the background worker checks for due reminders.</summary>
    [Range(1, 1440, ErrorMessage = "CheckIntervalMinutes must be between 1 and 1440.")]
    public int CheckIntervalMinutes { get; set; } = 15;

    /// <summary>Hours without an update before the assigned user is reminded about an open ticket.</summary>
    [Range(1, 8760, ErrorMessage = "AssigneeInactivityHours must be between 1 and 8760.")]
    public int AssigneeInactivityHours { get; set; } = 24;

    /// <summary>Hours an approval request may stay pending before approvers are reminded.</summary>
    [Range(1, 8760, ErrorMessage = "ApprovalPendingHours must be between 1 and 8760.")]
    public int ApprovalPendingHours { get; set; } = 24;

    /// <summary>Maximum number of tickets or approvals processed per worker pass.</summary>
    [Range(1, 1000, ErrorMessage = "BatchSize must be between 1 and 1000.")]
    public int BatchSize { get; set; } = 100;
}
