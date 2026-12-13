using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents a non-secret application configuration setting stored in the database.
/// </summary>
public class SystemSetting
{
    public Guid Id { get; set; }

    [Required]
    public string Key { get; set; } = string.Empty;

    [Required]
    public string Value { get; set; } = string.Empty;

    public string? Description { get; set; }

    public Guid? UpdatedByUserId { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public ApplicationUser? UpdatedByUser { get; set; }
}
