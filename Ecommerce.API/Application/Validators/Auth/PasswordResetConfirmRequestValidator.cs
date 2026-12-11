using System.Net.Mail;
using Ecommerce_Backend.Application.DTOs.Auth;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Auth;

public sealed class PasswordResetConfirmRequestValidator : AbstractValidator<PasswordResetConfirmRequest>
{
    public const int MaximumEmailLength = 256;
    public const int MaximumTokenLength = 4096;
    public const int MaximumPasswordLength = Ecommerce_Backend.Domain.Constants.PasswordPolicy.MaximumLength;

    public PasswordResetConfirmRequestValidator()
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

        RuleFor(request => request.Token)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Reset token is required.")
            .MaximumLength(MaximumTokenLength)
            .WithMessage("Reset token is too long.");

        RuleFor(request => request.NewPassword)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("New password is required.")
            .MinimumLength(Ecommerce_Backend.Domain.Constants.PasswordPolicy.MinimumLength)
            .WithMessage($"New password must be at least {Ecommerce_Backend.Domain.Constants.PasswordPolicy.MinimumLength} characters.")
            .MaximumLength(MaximumPasswordLength)
            .WithMessage($"New password must not exceed {MaximumPasswordLength} characters.");

        RuleFor(request => request.ConfirmPassword)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Password confirmation is required.")
            .Equal(request => request.NewPassword)
            .WithMessage("Password confirmation must match the new password.");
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
