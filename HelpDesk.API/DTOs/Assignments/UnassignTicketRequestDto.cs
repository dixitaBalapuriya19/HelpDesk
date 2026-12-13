using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.DTOs.Assignments;

/// <summary>
/// Optional request payload providing a reason when unassigning a ticket.
/// </summary>
public sealed class UnassignTicketRequestDto
{
    [MaxLength(500)]
    public string? Reason { get; set; }
}
