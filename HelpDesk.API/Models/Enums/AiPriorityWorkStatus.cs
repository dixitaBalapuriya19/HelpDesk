namespace HelpDesk.API.Models.Enums;

/// <summary>
/// Represents the processing state of a durable AI priority recommendation work item.
/// </summary>
public enum AiPriorityWorkStatus
{
    Pending = 1,
    Processing = 2,
    Completed = 3,
    Failed = 4
}
