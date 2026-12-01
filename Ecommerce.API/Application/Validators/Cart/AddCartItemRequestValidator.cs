using Ecommerce_Backend.Application.DTOs.Cart;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Cart;

public sealed class AddCartItemRequestValidator : AbstractValidator<AddCartItemRequest>
{
    public AddCartItemRequestValidator()
    {
        RuleFor(request => request.ProductId).GreaterThan(0);
        RuleFor(request => request.Quantity).GreaterThan(0);
    }
}
