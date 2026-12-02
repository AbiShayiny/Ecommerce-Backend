using Ecommerce_Backend.Application.DTOs.Payment;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Payment;

public sealed class SubmitPaymentReferenceRequestValidator : AbstractValidator<SubmitPaymentReferenceRequest>
{
    public SubmitPaymentReferenceRequestValidator()
    {
        RuleFor(request => request.TransactionReference)
            .NotEmpty();
    }
}
