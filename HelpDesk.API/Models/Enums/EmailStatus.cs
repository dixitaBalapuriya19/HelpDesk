namespace HelpDesk.API.Models.Enums;

/// <summary>
/// Represents the delivery status of an outbound email log entry.
/// </summary>
public enum EmailStatus
{
    Pending = 1,
    Sent = 2,
    Failed = 3
}
