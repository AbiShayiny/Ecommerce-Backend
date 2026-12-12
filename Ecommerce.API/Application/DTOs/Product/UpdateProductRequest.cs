using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Product
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    [JsonNumberHandling(JsonNumberHandling.Strict)]
    public sealed class UpdateProductRequest
    {
        public required string Name { get; init; }
        public string? Brand { get; init; }
        public required string Description { get; init; }
        public required int CategoryId { get; init; }
        public required decimal Price { get; init; }
        public required int StockQuantity { get; init; }
        public required int ExpectedStockQuantity { get; init; }
        public required int WarrantyDurationMonths { get; init; }
        public IReadOnlyList<ProductSpecificationDto>? Specifications { get; init; }
    }
}
