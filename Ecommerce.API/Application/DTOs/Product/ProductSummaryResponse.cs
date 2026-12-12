namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class ProductSummaryResponse
    {
        public int Id { get; init; }
        public required string Name { get; init; }
        public string? Brand { get; init; }
        public int CategoryId { get; init; }
        public decimal Price { get; init; }
        public bool IsInStock { get; init; }
        public int WarrantyDurationMonths { get; init; }
        public DateTime CreatedAt { get; init; }
        public string? ImageUrl { get; init; }
        public double? AverageRating { get; init; }
        public int ReviewCount { get; init; }
    }
}
