using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.DTOs.Reimbursements;

/// <summary>
/// Reimbursement request state, derived from the most recent approval request on the ticket.
/// <see cref="NotRequested"/> means no approval request exists yet (for example, the amount is below the threshold).
/// </summary>
public enum ReimbursementRequestStatus
{
    NotRequested = 1,
    Pending = 2,
    Approved = 3,
    Rejected = 4
}

/// <summary>
/// Admin query parameters for listing reimbursements. Dates are UTC and inclusive.
/// <c>Created*</c> filters on when the reimbursement was recorded; <c>Expense*</c> filters on the expense date.
/// </summary>
public sealed class ReimbursementListQueryParametersDto : IValidatableObject
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    [Range(1, int.MaxValue, ErrorMessage = "Page must be at least 1.")]
    public int Page { get; set; } = DefaultPage;

    [Range(1, int.MaxValue, ErrorMessage = "PageSize must be at least 1.")]
    public int PageSize { get; set; } = DefaultPageSize;

    public ReimbursementRequestStatus? Status { get; set; }

    public DateTimeOffset? CreatedFromUtc { get; set; }

    public DateTimeOffset? CreatedToUtc { get; set; }

    public DateTimeOffset? ExpenseFromUtc { get; set; }

    public DateTimeOffset? ExpenseToUtc { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Status.HasValue && !Enum.IsDefined(Status.Value))
        {
            yield return new ValidationResult("Status must be a valid reimbursement status.", [nameof(Status)]);
        }

        if (CreatedFromUtc.HasValue && CreatedToUtc.HasValue && CreatedFromUtc > CreatedToUtc)
        {
            yield return new ValidationResult(
                "CreatedFromUtc cannot be later than CreatedToUtc.",
                [nameof(CreatedFromUtc), nameof(CreatedToUtc)]);
        }

        if (ExpenseFromUtc.HasValue && ExpenseToUtc.HasValue && ExpenseFromUtc > ExpenseToUtc)
        {
            yield return new ValidationResult(
                "ExpenseFromUtc cannot be later than ExpenseToUtc.",
                [nameof(ExpenseFromUtc), nameof(ExpenseToUtc)]);
        }
    }
}

/// <summary>
/// One reimbursement row in the Admin reimbursement list.
/// </summary>
public sealed class AdminReimbursementListItemDto
{
    public Guid Id { get; init; }

    public Guid TicketId { get; init; }

    public string TicketNumber { get; init; } = string.Empty;

    public string TicketTitle { get; init; } = string.Empty;

    public string RequesterName { get; init; } = string.Empty;

    public ReimbursementRequestStatus RequestStatus { get; init; }

    public decimal RequestedAmount { get; init; }

    public decimal? ApprovedAmount { get; init; }

    public DateTimeOffset ExpenseDate { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }
}

public sealed class AdminReimbursementListResponseDto
{
    public IReadOnlyList<AdminReimbursementListItemDto> Items { get; init; } = [];

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int TotalCount { get; init; }

    public int TotalPages { get; init; }
}
