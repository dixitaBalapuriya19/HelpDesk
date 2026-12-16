using FluentValidation;
using HelpDesk.API.DTOs.Tickets;

namespace HelpDesk.API.Validators;

/// <summary>
/// FluentValidation rules for <see cref="CreateTicketRequestDto"/>.
/// </summary>
public sealed class CreateTicketRequestValidator : AbstractValidator<CreateTicketRequestDto>
{
    public CreateTicketRequestValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("Ticket title is required.")
            .MaximumLength(200);

        RuleFor(x => x.Description)
            .NotEmpty().WithMessage("Ticket description is required.")
            .MaximumLength(4000);

        RuleFor(x => x.SubCategoryId)
            .NotNull().WithMessage("SubCategoryId is required.")
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithMessage("SubCategoryId must be a valid non-empty GUID.");

        RuleFor(x => x.RequesterUserId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithMessage("RequesterUserId must be a valid non-empty GUID when provided.");
    }
}
