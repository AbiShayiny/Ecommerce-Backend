using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class ProductListQueryValidator : AbstractValidator<ProductListQuery>
    {
        private static readonly HashSet<string> AllowedSorts = new(StringComparer.Ordinal)
        {
            ProductListQuery.NewestSort,
            ProductListQuery.PriceAscendingSort,
            ProductListQuery.PriceDescendingSort,
            ProductListQuery.NameAscendingSort
        };

        public ProductListQueryValidator()
        {
            RuleFor(query => query.Page).GreaterThanOrEqualTo(1);
            RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
            RuleFor(query => query.CategoryId).GreaterThan(0);

            RuleFor(query => query.MinPrice).Must(IsPriceBound)
                .WithMessage("Minimum price must be nonnegative and exactly representable as decimal(18,2).");
            RuleFor(query => query.MaxPrice).Must(IsPriceBound)
                .WithMessage("Maximum price must be nonnegative and exactly representable as decimal(18,2).");
            RuleFor(query => query.MinPrice)
                .LessThanOrEqualTo(query => query.MaxPrice)
                .When(query => query.MinPrice.HasValue && query.MaxPrice.HasValue);

            RuleFor(query => query.Search).MaximumLength(100);
            RuleFor(query => query.Brand).MaximumLength(100)
                .Must(value => value is null || !string.IsNullOrWhiteSpace(value))
                .WithMessage("Brand must not be empty when supplied.");
            RuleFor(query => query.MinimumRating)
                .InclusiveBetween(1m, 5m)
                .When(query => query.MinimumRating.HasValue)
                .WithMessage("Minimum rating must be between 1 and 5.");
            RuleFor(query => query.Sort)
                .Must(sort => AllowedSorts.Contains(sort))
                .WithMessage("Sort must be newest, priceAsc, priceDesc, or nameAsc.");
        }

        private static bool IsPriceBound(decimal? price) =>
            price is null or 0m || ProductPriceRules.IsValid(price.Value);
    }
}
