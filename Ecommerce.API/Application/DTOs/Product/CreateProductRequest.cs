namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class CreateProductRequest
    {
        public required string Name { get; init; }
        public required string Description { get; init; }
        public int CategoryId { get; init; }
        public decimal Price { get; init; }
        public int StockQuantity { get; init; }
        public int WarrantyDurationMonths { get; init; }
        public IReadOnlyList<ProductSpecificationDto>? Specifications { get; init; }
    }
}
