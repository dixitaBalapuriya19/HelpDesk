using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents an AI-generated summary of a ticket and its discussion at a point in time.
/// </summary>
public class TicketSummary
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    [Required]
    public string SummaryText { get; set; } = string.Empty;

    public string? ModelName { get; set; }

    public Guid GeneratedByUserId { get; set; }

    public DateTimeOffset GeneratedAtUtc { get; set; }

    public DateTimeOffset SourceUpdatedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public ApplicationUser GeneratedByUser { get; set; } = null!;
}
