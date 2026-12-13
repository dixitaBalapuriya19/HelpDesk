using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents an immutable comment posted on a helpdesk ticket.
/// </summary>
public class TicketComment
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public Guid UserId { get; set; }

    [Required]
    public string Message { get; set; } = string.Empty;

    public bool IsInternal { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;

    public ApplicationUser User { get; set; } = null!;
}
