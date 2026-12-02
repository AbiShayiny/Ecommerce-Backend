using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class SupplierProductListQuery
    {
        public const string AllAvailability = "all";
        public const string InStockAvailability = "inStock";
        public const string OutOfStockAvailability = "outOfStock";

        private string? _search;

        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
        public string? Search
        {
            get => _search;
            set => _search = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        public int? CategoryId { get; set; }
        public decimal? MinPrice { get; set; }
        public decimal? MaxPrice { get; set; }
        public string Sort { get; set; } = ProductListQuery.NewestSort;
        public ProductStatus? Status { get; set; }
        public ProductModerationStatus? ModerationStatus { get; set; }
        public string Availability { get; set; } = AllAvailability;
        public bool? InStock { get; set; }
        public DateOnly? CreatedFrom { get; set; }
        public DateOnly? CreatedTo { get; set; }
    }
}
