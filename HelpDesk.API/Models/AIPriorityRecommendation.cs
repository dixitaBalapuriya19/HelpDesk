using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents an AI-generated ticket priority recommendation and optional human review decision.
/// </summary>
public class AIPriorityRecommendation
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public TicketPriority RecommendedPriority { get; set; }

    [Required]
    public string Explanation { get; set; } = string.Empty;

    public string? ModelName { get; set; }

    public bool? IsAccepted { get; set; }

    public Guid? ReviewedByUserId { get; set; }

    public DateTimeOffset? ReviewedAtUtc { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public ApplicationUser? ReviewedByUser { get; set; }
}
