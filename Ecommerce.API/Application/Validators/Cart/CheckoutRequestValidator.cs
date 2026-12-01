using Ecommerce_Backend.Application.DTOs.Cart;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Cart;

public sealed class CheckoutRequestValidator : AbstractValidator<CheckoutRequest>
{
    public CheckoutRequestValidator()
    {
        RuleFor(request => request.PaymentMethod).IsInEnum();
    }
}
