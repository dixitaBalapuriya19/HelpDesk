using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.Models;

/// <summary>
/// An append-only record of a sensitive administrative change (accounts, roles, catalogue, settings).
/// Never stores passwords or password hashes.
/// </summary>
public class AuditEntry
{
    public Guid Id { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>The user who made the change. Null only for system-initiated changes.</summary>
    public Guid? ActorUserId { get; set; }

    [Required]
    [MaxLength(256)]
    public string ActorEmail { get; set; } = string.Empty;

    /// <summary>Area of the system, for example "Users", "Categories", "SubCategories" or "Settings".</summary>
    [Required]
    [MaxLength(50)]
    public string Area { get; set; } = string.Empty;

    /// <summary>What happened, for example "Created", "Updated", "RolesChanged" or "StatusChanged".</summary>
    [Required]
    [MaxLength(50)]
    public string Action { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string TargetId { get; set; } = string.Empty;

    /// <summary>Human-readable description of the target, for example an email address or category name.</summary>
    [MaxLength(256)]
    public string? TargetLabel { get; set; }

    /// <summary>Short, sanitized description of what changed. Must never contain secrets.</summary>
    [Required]
    [MaxLength(1000)]
    public string Summary { get; set; } = string.Empty;

    [MaxLength(64)]
    public string? IpAddress { get; set; }
}
