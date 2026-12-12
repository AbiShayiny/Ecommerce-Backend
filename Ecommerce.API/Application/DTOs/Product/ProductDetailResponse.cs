namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed record PublicProductSupplierSummary(string BusinessName);

    public sealed class ProductDetailResponse
    {
        public int Id { get; init; }
        public required string Name { get; init; }
        public string? Brand { get; init; }
        public required string Description { get; init; }
        public int CategoryId { get; init; }
        public required ProductCategorySummary Category { get; init; }
        public decimal Price { get; init; }
        public bool IsInStock { get; init; }
        public int WarrantyDurationMonths { get; init; }
        public DateTime CreatedAt { get; init; }
        public required PublicProductSupplierSummary Supplier { get; init; }
        public IReadOnlyList<ProductSpecificationDto> Specifications { get; init; } = Array.Empty<ProductSpecificationDto>();
        public IReadOnlyList<PublicProductImageResponse> Images { get; init; } = Array.Empty<PublicProductImageResponse>();
        public double? AverageRating { get; init; }
        public int ReviewCount { get; init; }
    }
}
