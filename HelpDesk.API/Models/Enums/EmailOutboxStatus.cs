namespace HelpDesk.API.Models.Enums;

/// <summary>
/// Represents the processing state of a durable outbound email outbox item.
/// </summary>
public enum EmailOutboxStatus
{
    Pending = 1,
    Processing = 2,
    Sent = 3,
    Failed = 4
}
