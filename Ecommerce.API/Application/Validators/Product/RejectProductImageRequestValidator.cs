using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class RejectProductImageRequestValidator : AbstractValidator<RejectProductImageRequest>
    {
        public RejectProductImageRequestValidator()
        {
            RuleFor(request => request.Reason).NotEmpty();
        }
    }
}
