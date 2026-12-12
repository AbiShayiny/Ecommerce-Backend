namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class ProductListQuery
    {
        public const string NewestSort = "newest";
        public const string PriceAscendingSort = "priceAsc";
        public const string PriceDescendingSort = "priceDesc";
        public const string NameAscendingSort = "nameAsc";

        private string? _search;

        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
        public int? CategoryId { get; set; }
        public decimal? MinPrice { get; set; }
        public decimal? MaxPrice { get; set; }
        public string? Brand { get; set; }
        public decimal? MinimumRating { get; set; }

        /// <summary>
        /// Search text for future matching against product names and descriptions.
        /// </summary>
        public string? Search
        {
            get => _search;
            set => _search = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        public string Sort { get; set; } = NewestSort;
    }
}
