namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class PublicProductImageResponse
    {
        public int Id { get; init; }
        public string? ImageUrl { get; init; }
        public int DisplayOrder { get; init; }
        public bool IsCoverImage { get; init; }
    }
}
