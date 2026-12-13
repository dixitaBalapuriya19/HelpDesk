using FluentValidation;
using HelpDesk.API.DTOs.Approvals;
using HelpDesk.API.Models.Enums;

namespace HelpDesk.API.Validators;

/// <summary>
/// FluentValidation rules for <see cref="ApprovalDecisionRequestDto"/>.
/// </summary>
public sealed class ApprovalDecisionRequestValidator : AbstractValidator<ApprovalDecisionRequestDto>
{
    public ApprovalDecisionRequestValidator()
    {
        RuleFor(x => x.Decision)
            .NotNull().WithMessage("Decision is required.")
            .Must(d => d.HasValue && Enum.IsDefined(d.Value) && d.Value != ApprovalStatus.Pending)
            .WithMessage("Decision must be either 'Approved' or 'Rejected'.");

        RuleFor(x => x.ApprovalRemarks)
            .MaximumLength(ApprovalDecisionRequestDto.MaxRemarksLength);

        When(x => x.Decision == ApprovalStatus.Rejected, () =>
        {
            RuleFor(x => x.ApprovalRemarks)
                .Must(r => !string.IsNullOrWhiteSpace(r))
                .WithMessage("ApprovalRemarks are required when rejecting an approval request.");

            RuleFor(x => x.ApprovedAmount)
                .Null()
                .WithMessage("ApprovedAmount must not be provided when rejecting an approval request.");
        });

        When(x => x.Decision == ApprovalStatus.Approved && x.ApprovedAmount.HasValue, () =>
        {
            RuleFor(x => x.ApprovedAmount!.Value)
                .GreaterThan(0m)
                .WithMessage("ApprovedAmount must be greater than zero.");
        });
    }
}
