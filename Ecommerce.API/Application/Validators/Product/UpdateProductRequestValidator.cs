using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class UpdateProductRequestValidator : AbstractValidator<UpdateProductRequest>
    {
        public UpdateProductRequestValidator()
        {
            RuleFor(request => request.Name)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .Must(name => name.Trim().Length <= 200)
                .WithMessage("Name must be at most 200 characters after trimming.");

            RuleFor(request => request.Description)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .Must(description => description.Trim().Length <= 2000)
                .WithMessage("Description must be at most 2000 characters after trimming.");

            RuleFor(request => request.CategoryId).GreaterThan(0);
            RuleFor(request => request.Price)
                .Must(ProductPriceRules.IsValid)
                .WithMessage("Price must be positive and exactly representable as decimal(18,2).");
            RuleFor(request => request.StockQuantity).GreaterThanOrEqualTo(0);
            RuleFor(request => request.ExpectedStockQuantity).GreaterThanOrEqualTo(0);
            RuleFor(request => request.WarrantyDurationMonths).InclusiveBetween(0, 120);

            RuleFor(request => request.Specifications)
                .Cascade(CascadeMode.Stop)
                .Must(specifications => specifications is null || specifications.Count <= 50)
                .WithMessage("A product may have at most 50 specifications.")
                .Must(HaveUniqueSpecificationKeys)
                .WithMessage("Specification keys must be unique after trimming and ignoring case.");

            RuleForEach(request => request.Specifications)
                .NotNull()
                .SetValidator(new ProductSpecificationDtoValidator());
        }

        private static bool HaveUniqueSpecificationKeys(IReadOnlyList<ProductSpecificationDto>? specifications)
        {
            if (specifications is null)
            {
                return true;
            }

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var specification in specifications)
            {
                var key = specification?.Key?.Trim();
                if (!string.IsNullOrEmpty(key) && !keys.Add(key))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
