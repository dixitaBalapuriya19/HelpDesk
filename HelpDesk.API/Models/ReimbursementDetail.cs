using System.ComponentModel.DataAnnotations;

namespace HelpDesk.API.Models;

/// <summary>
/// Represents reimbursement financial details associated with a ticket.
/// </summary>
public class ReimbursementDetail
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public decimal RequestedAmount { get; set; }

    public decimal? ApprovedAmount { get; set; }

    [Required]
    public string ExpenseDescription { get; set; } = string.Empty;

    public DateTimeOffset ExpenseDate { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public Ticket Ticket { get; set; } = null!;
}
