namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class UpdateProductRequest
    {
        public required string Name { get; init; }
        public required string Description { get; init; }
        public required int CategoryId { get; init; }
        public required decimal Price { get; init; }
        public required int StockQuantity { get; init; }
        public required int WarrantyDurationMonths { get; init; }
        public IReadOnlyList<ProductSpecificationDto>? Specifications { get; init; }
    }
}
