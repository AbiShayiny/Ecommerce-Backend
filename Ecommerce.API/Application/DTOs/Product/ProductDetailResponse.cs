namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class ProductDetailResponse
    {
        public int Id { get; init; }
        public required string Name { get; init; }
        public required string Description { get; init; }
        public int CategoryId { get; init; }
        public decimal Price { get; init; }
        public bool IsInStock { get; init; }
        public int WarrantyDurationMonths { get; init; }
        public DateTime CreatedAt { get; init; }
        public IReadOnlyList<ProductSpecificationDto> Specifications { get; init; } = Array.Empty<ProductSpecificationDto>();
        public IReadOnlyList<PublicProductImageResponse> Images { get; init; } = Array.Empty<PublicProductImageResponse>();
    }
}
