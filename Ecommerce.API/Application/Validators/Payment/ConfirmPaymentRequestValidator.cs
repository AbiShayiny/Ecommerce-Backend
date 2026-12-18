using Ecommerce_Backend.Application.DTOs.Payment;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Payment;

public sealed class ConfirmPaymentRequestValidator : AbstractValidator<ConfirmPaymentRequest>
{
    public ConfirmPaymentRequestValidator()
    {
        RuleFor(request => request.FundsReceived)
            .Equal(true)
            .WithMessage("FundsReceived must be true.");
        RuleFor(request => request.ReceivedAmount)
            .NotNull()
            .WithMessage("ReceivedAmount is required.");
    }
}
