using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed record ProductCategorySummary(int Id, string Code, string Name);

    public sealed class SupplierProductDetailResponse
    {
        public int Id { get; init; }
        public int SupplierId { get; init; }
        public int CategoryId { get; init; }
        public ProductCategorySummary? Category { get; init; }
        public required string Name { get; init; }
        public required string Description { get; init; }
        public decimal Price { get; init; }
        public int StockQuantity { get; init; }
        public int WarrantyDurationMonths { get; init; }
        public ProductStatus Status { get; init; }
        public ProductModerationStatus ModerationStatus { get; init; } = ProductModerationStatus.Active;
        public string? SuspensionReason { get; init; }
        public DateTime CreatedAt { get; init; }
        public DateTime? UpdatedAt { get; init; }
        public IReadOnlyList<ProductSpecificationDto> Specifications { get; init; } = Array.Empty<ProductSpecificationDto>();
        public IReadOnlyList<SupplierProductImageResponse> Images { get; init; } = Array.Empty<SupplierProductImageResponse>();
    }
}
