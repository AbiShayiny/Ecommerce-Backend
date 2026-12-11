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

            RuleFor(query => query.MinPrice).GreaterThanOrEqualTo(0m);
            RuleFor(query => query.MaxPrice).GreaterThanOrEqualTo(0m);
            RuleFor(query => query.MinPrice)
                .LessThanOrEqualTo(query => query.MaxPrice)
                .When(query => query.MinPrice.HasValue && query.MaxPrice.HasValue);

            RuleFor(query => query.Sort)
                .Must(sort => AllowedSorts.Contains(sort))
                .WithMessage("Sort must be newest, priceAsc, priceDesc, or nameAsc.");
            RuleFor(query => query.Status).IsInEnum();
            RuleFor(query => query.Availability)
                .Must(availability => AllowedAvailability.Contains(availability))
                .WithMessage("Availability must be all, inStock, or outOfStock.");

            RuleFor(query => query.CreatedFrom)
                .LessThanOrEqualTo(query => query.CreatedTo)
                .When(query => query.CreatedFrom.HasValue && query.CreatedTo.HasValue);
        }
    }
}
