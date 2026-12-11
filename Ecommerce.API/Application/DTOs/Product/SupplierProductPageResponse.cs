using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed record SupplierProductListItemResponse(
        int Id,
        int CategoryId,
        string Name,
        decimal Price,
        int StockQuantity,
        ProductStatus Status,
        ProductModerationStatus ModerationStatus,
        DateTime CreatedAt);

    public sealed class SupplierProductPageResponse
    {
        public IReadOnlyList<SupplierProductListItemResponse> Items { get; init; } = Array.Empty<SupplierProductListItemResponse>();
        public int Page { get; init; }
        public int PageSize { get; init; }
        public int TotalCount { get; init; }
        public int TotalPages { get; init; }
    }
}
