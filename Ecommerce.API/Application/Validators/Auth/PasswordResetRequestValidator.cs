using System.Net.Mail;
using Ecommerce_Backend.Application.DTOs.Auth;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Auth;

public sealed class PasswordResetRequestValidator : AbstractValidator<PasswordResetRequest>
{
    public const int MaximumEmailLength = 256;

    public PasswordResetRequestValidator()
    {
        RuleFor(request => request.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Email is required.")
            .MaximumLength(MaximumEmailLength)
            .WithMessage($"Email must not exceed {MaximumEmailLength} characters.")
            .EmailAddress()
            .WithMessage("Email must be a valid email address.")
            .Must(IsSingleAddress)
            .WithMessage("Email must be a valid email address.");
    }

    private static bool IsSingleAddress(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var candidate = email.Trim();
        return MailAddress.TryCreate(candidate, out var address) &&
            string.Equals(candidate, address.Address, StringComparison.Ordinal);
    }
}
