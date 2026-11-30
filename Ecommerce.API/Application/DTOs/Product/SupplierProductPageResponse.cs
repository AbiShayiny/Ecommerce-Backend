namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class SupplierProductPageResponse
    {
        public IReadOnlyList<SupplierProductResponse> Items { get; init; } = Array.Empty<SupplierProductResponse>();
        public int Page { get; init; }
        public int PageSize { get; init; }
        public int TotalCount { get; init; }
        public int TotalPages { get; init; }
    }
}
