using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.TicketComments;

/// <summary>
/// Request payload for creating an immutable comment on a support ticket.
/// </summary>
public sealed class CreateTicketCommentRequestDto
{
    [Required]
    [MaxLength(2000)]
    public string Message { get; set; } = string.Empty;

    public bool IsInternal { get; set; } = false;
}
