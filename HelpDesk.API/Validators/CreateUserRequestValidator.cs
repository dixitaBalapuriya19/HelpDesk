using FluentValidation;
using HelpDesk.API.DTOs.Users;

namespace HelpDesk.API.Validators;

/// <summary>
/// FluentValidation rules for <see cref="CreateUserRequestDto"/>.
/// </summary>
public sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequestDto>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("A valid email address is required.")
            .MaximumLength(256);

        RuleFor(x => x.FirstName)
            .NotEmpty().WithMessage("FirstName is required.")
            .MaximumLength(100);

        RuleFor(x => x.LastName)
            .NotEmpty().WithMessage("LastName is required.")
            .MaximumLength(100);

        RuleFor(x => x.TemporaryPassword)
            .NotEmpty().WithMessage("TemporaryPassword is required.")
            .MinimumLength(8)
            .MaximumLength(128);

        RuleFor(x => x.Roles)
            .NotEmpty().WithMessage("At least one role is required.");
    }
}
