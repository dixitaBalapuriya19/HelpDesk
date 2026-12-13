using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Reimbursements;

/// <summary>
/// Safe projection of expense reimbursement details associated with a ticket.
/// </summary>
public sealed class ReimbursementDetailResponseDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public string TicketNumber { get; init; } = string.Empty;

    public string TicketTitle { get; init; } = string.Empty;

    public TicketStatus TicketStatus { get; init; }

    public string CategoryName { get; init; } = string.Empty;

    public string SubCategoryName { get; init; } = string.Empty;

    public decimal RequestedAmount { get; init; }

    public decimal? ApprovedAmount { get; init; }

    public decimal ApprovalThreshold { get; init; }

    public bool ExceedsApprovalThreshold { get; init; }

    public string ExpenseDescription { get; init; } = string.Empty;

    public DateTimeOffset ExpenseDate { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTimeOffset? UpdatedAtUtc { get; init; }
}
