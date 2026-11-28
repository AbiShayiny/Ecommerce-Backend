namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class ProductPageResponse
    {
        public IReadOnlyList<ProductSummaryResponse> Items { get; init; } = Array.Empty<ProductSummaryResponse>();
        public int Page { get; init; }
        public int PageSize { get; init; }
        public int TotalCount { get; init; }
        public int TotalPages { get; init; }
    }
}
