using FluentValidation;
using HelpDesk.API.DTOs.Auth;

namespace HelpDesk.API.Validators;

/// <summary>
/// FluentValidation rules for <see cref="LoginRequestDto"/>.
/// </summary>
public sealed class LoginRequestValidator : AbstractValidator<LoginRequestDto>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("A valid email address is required.")
            .MaximumLength(256);

        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Password is required.");
    }
}
