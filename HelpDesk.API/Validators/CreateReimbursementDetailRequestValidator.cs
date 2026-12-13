using FluentValidation;
using HelpDesk.API.DTOs.Reimbursements;
using HelpDesk.API.Services;

namespace HelpDesk.API.Validators;

/// <summary>
/// FluentValidation rules for <see cref="CreateReimbursementDetailRequestDto"/>.
/// </summary>
public sealed class CreateReimbursementDetailRequestValidator : AbstractValidator<CreateReimbursementDetailRequestDto>
{
    public CreateReimbursementDetailRequestValidator()
    {
        RuleFor(x => x.RequestedAmount)
            .NotNull().WithMessage("RequestedAmount is required.")
            .GreaterThan(0m).WithMessage("RequestedAmount must be greater than zero.");

        RuleFor(x => x.ExpenseDescription)
            .NotEmpty().WithMessage("ExpenseDescription is required.")
            .MaximumLength(ReimbursementService.MaxDescriptionLength);

        RuleFor(x => x.ExpenseDate)
            .NotNull().WithMessage("ExpenseDate is required.");
    }
}
