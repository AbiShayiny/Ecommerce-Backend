using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class SuspendProductRequestValidator : AbstractValidator<SuspendProductRequest>
    {
        public SuspendProductRequestValidator()
        {
            RuleFor(request => request.Reason).NotEmpty();
        }
    }
}
