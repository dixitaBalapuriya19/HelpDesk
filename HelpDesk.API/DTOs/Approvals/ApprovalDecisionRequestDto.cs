using System.ComponentModel.DataAnnotations;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Services;

namespace HelpDesk.API.DTOs.Approvals;

/// <summary>
/// Request payload for approving or rejecting a pending approval request.
/// </summary>
public sealed class ApprovalDecisionRequestDto : IValidatableObject
{
    public const int MaxRemarksLength = 1000;

    [Required]
    public ApprovalStatus? Decision { get; set; }

    [MaxLength(MaxRemarksLength)]
    public string? ApprovalRemarks { get; set; }

    public decimal? ApprovedAmount { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Decision.HasValue ||
            !Enum.IsDefined(Decision.Value) ||
            Decision.Value == ApprovalStatus.Pending)
        {
            yield return new ValidationResult(
                "Decision must be either 'Approved' or 'Rejected'.",
                [nameof(Decision)]);
            yield break;
        }

        if (Decision.Value == ApprovalStatus.Rejected)
        {
            if (string.IsNullOrWhiteSpace(ApprovalRemarks))
            {
                yield return new ValidationResult(
                    "ApprovalRemarks are required when rejecting an approval request.",
                    [nameof(ApprovalRemarks)]);
            }

            if (ApprovedAmount.HasValue)
            {
                yield return new ValidationResult(
                    "ApprovedAmount must not be provided when rejecting an approval request.",
                    [nameof(ApprovedAmount)]);
            }
        }

        if (ApprovalRemarks is not null && ApprovalRemarks.Trim().Length > MaxRemarksLength)
        {
            yield return new ValidationResult(
                $"ApprovalRemarks must not exceed {MaxRemarksLength} characters.",
                [nameof(ApprovalRemarks)]);
        }

        if (Decision.Value == ApprovalStatus.Approved && ApprovedAmount.HasValue)
        {
            if (!ReimbursementService.TryValidateCurrencyAmount(
                    ApprovedAmount.Value,
                    "ApprovedAmount",
                    out _,
                    out var amountError))
            {
                yield return new ValidationResult(amountError!, [nameof(ApprovedAmount)]);
            }
        }
    }
}
