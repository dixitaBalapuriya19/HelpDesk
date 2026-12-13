using FluentValidation;
using HelpDesk.API.DTOs.Tickets;

namespace HelpDesk.API.Validators;

/// <summary>
/// FluentValidation rules for <see cref="UpdateTicketStatusRequestDto"/>.
/// </summary>
public sealed class UpdateTicketStatusRequestValidator : AbstractValidator<UpdateTicketStatusRequestDto>
{
    public UpdateTicketStatusRequestValidator()
    {
        RuleFor(x => x.NewStatus)
            .NotNull().WithMessage("NewStatus is required.")
            .IsInEnum().WithMessage("NewStatus must be a valid ticket status.");

        RuleFor(x => x.Remarks)
            .MaximumLength(500);
    }
}
