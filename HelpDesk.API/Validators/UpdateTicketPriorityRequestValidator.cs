using FluentValidation;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Services;

namespace HelpDesk.API.Validators;

/// <summary>
/// FluentValidation rules for <see cref="UpdateTicketPriorityRequestDto"/>.
/// </summary>
public sealed class UpdateTicketPriorityRequestValidator : AbstractValidator<UpdateTicketPriorityRequestDto>
{
    public UpdateTicketPriorityRequestValidator()
    {
        RuleFor(x => x.NewPriority)
            .NotNull().WithMessage("NewPriority is required.")
            .IsInEnum().WithMessage("NewPriority must be a valid ticket priority.");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("A non-empty reason is required when changing ticket priority.")
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithMessage("A non-empty reason is required when changing ticket priority.")
            .MaximumLength(TicketPriorityService.MaxReasonLength);
    }
}
