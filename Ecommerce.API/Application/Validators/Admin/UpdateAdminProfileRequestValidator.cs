using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Application.DTOs.Admin;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Admin;

public sealed class UpdateAdminProfileRequestValidator : AbstractValidator<UpdateAdminProfileRequest>
{
    public const int MaximumPhoneLength = 32;

    public UpdateAdminProfileRequestValidator()
    {
        RuleFor(request => request.PhoneNumber)
            .Must((request, _) => request.PhoneNumberWasProvided)
            .WithMessage("PhoneNumber is required.");

        RuleFor(request => request.PhoneNumber)
            .Must(phoneNumber => phoneNumber is null || !string.IsNullOrWhiteSpace(phoneNumber))
            .WithMessage("PhoneNumber must be null or a non-empty phone number.");

        RuleFor(request => request.PhoneNumber)
            .Must(phoneNumber => phoneNumber is null || phoneNumber.Length <= MaximumPhoneLength)
            .WithMessage($"PhoneNumber must not exceed {MaximumPhoneLength} characters.");

        RuleFor(request => request.PhoneNumber)
            .Must(phoneNumber => phoneNumber is null || new PhoneAttribute().IsValid(phoneNumber))
            .WithMessage("PhoneNumber must be a valid phone number.");
    }
}
