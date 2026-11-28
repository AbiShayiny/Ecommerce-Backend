using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class ProductSpecificationDtoValidator : AbstractValidator<ProductSpecificationDto>
    {
        public ProductSpecificationDtoValidator()
        {
            RuleFor(specification => specification.Key)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .Must(key => key.Trim().Length <= 100)
                .WithMessage("Key must be at most 100 characters after trimming.");

            RuleFor(specification => specification.Value)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .Must(value => value.Trim().Length <= 500)
                .WithMessage("Value must be at most 500 characters after trimming.");
        }
    }
}
