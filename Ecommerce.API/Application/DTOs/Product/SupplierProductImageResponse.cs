using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class SupplierProductImageResponse
    {
        public int Id { get; init; }
        public string? ImageUrl { get; init; }
        public int DisplayOrder { get; init; }
        public bool IsPrimary { get; init; }
        public ProductImageModerationStatus ModerationStatus { get; init; }
        public string? RejectionReason { get; init; }
    }
}
