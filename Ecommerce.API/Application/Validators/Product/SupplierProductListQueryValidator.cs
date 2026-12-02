using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class SupplierProductListQueryValidator : AbstractValidator<SupplierProductListQuery>
    {
        private static readonly HashSet<string> AllowedSorts = new(StringComparer.Ordinal)
        {
            ProductListQuery.NewestSort,
            ProductListQuery.PriceAscendingSort,
            ProductListQuery.PriceDescendingSort,
            ProductListQuery.NameAscendingSort
        };

        private static readonly HashSet<string> AllowedAvailability = new(StringComparer.Ordinal)
        {
            SupplierProductListQuery.AllAvailability,
            SupplierProductListQuery.InStockAvailability,
            SupplierProductListQuery.OutOfStockAvailability
        };

        public SupplierProductListQueryValidator()
        {
            RuleFor(query => query.Page).GreaterThanOrEqualTo(1);
            RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
            RuleFor(query => query.Search).MaximumLength(100);
            RuleFor(query => query.CategoryId).GreaterThan(0);

            RuleFor(query => query.MinPrice).Must(IsPriceBound)
                .WithMessage("Minimum price must be nonnegative and exactly representable as decimal(18,2).");
            RuleFor(query => query.MaxPrice).Must(IsPriceBound)
                .WithMessage("Maximum price must be nonnegative and exactly representable as decimal(18,2).");
            RuleFor(query => query.MinPrice)
                .LessThanOrEqualTo(query => query.MaxPrice)
                .When(query => query.MinPrice.HasValue && query.MaxPrice.HasValue);

            RuleFor(query => query.Sort)
                .Must(sort => AllowedSorts.Contains(sort))
                .WithMessage("Sort must be newest, priceAsc, priceDesc, or nameAsc.");
            RuleFor(query => query.Status).IsInEnum();
            RuleFor(query => query.ModerationStatus).IsInEnum();
            RuleFor(query => query.Availability)
                .Must(availability => AllowedAvailability.Contains(availability))
                .WithMessage("Availability must be all, inStock, or outOfStock.");
            RuleFor(query => query.InStock)
                .Must((query, inStock) => inStock is null || query.Availability == SupplierProductListQuery.AllAvailability
                    || query.Availability == (inStock.Value
                        ? SupplierProductListQuery.InStockAvailability
                        : SupplierProductListQuery.OutOfStockAvailability))
                .WithMessage("InStock and availability must agree when both specify a stock condition.");

            RuleFor(query => query.CreatedFrom)
                .LessThanOrEqualTo(query => query.CreatedTo)
                .When(query => query.CreatedFrom.HasValue && query.CreatedTo.HasValue);
        }

        private static bool IsPriceBound(decimal? price) =>
            price is null or 0m || ProductPriceRules.IsValid(price.Value);
    }
}
