using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Reimbursements;

/// <summary>
/// Request payload for submitting expense reimbursement details on an Expense Reimbursement ticket.
/// </summary>
public sealed class CreateReimbursementDetailRequestDto : IValidatableObject
{
    [Required]
    public decimal? RequestedAmount { get; set; }

    [Required]
    [MaxLength(ReimbursementService.MaxDescriptionLength)]
    public string ExpenseDescription { get; set; } = string.Empty;

    [Required]
    public DateTimeOffset? ExpenseDate { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        ReimbursementService.ValidateExpenseInputs(
            RequestedAmount,
            ExpenseDescription,
            ExpenseDate);
}
