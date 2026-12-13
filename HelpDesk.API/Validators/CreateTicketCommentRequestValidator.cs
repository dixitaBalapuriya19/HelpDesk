using FluentValidation;
using HelpDesk.API.DTOs.TicketComments;

namespace HelpDesk.API.Validators;

/// <summary>
/// FluentValidation rules for <see cref="CreateTicketCommentRequestDto"/>.
/// </summary>
public sealed class CreateTicketCommentRequestValidator : AbstractValidator<CreateTicketCommentRequestDto>
{
    public CreateTicketCommentRequestValidator()
    {
        RuleFor(x => x.Message)
            .NotEmpty().WithMessage("Comment message is required.")
            .Must(m => !string.IsNullOrWhiteSpace(m)).WithMessage("Comment message cannot be whitespace only.")
            .MaximumLength(2000);
    }
}
