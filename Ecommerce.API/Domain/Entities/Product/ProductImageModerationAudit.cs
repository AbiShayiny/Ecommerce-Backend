using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Domain.Entities.Product;

public sealed class ProductImageModerationAudit
{
    public Guid Id { get; init; }
    public int ProductImageId { get; init; }
    public Guid AdminUserId { get; init; }
    public ProductImageModerationStatus PreviousStatus { get; init; }
    public ProductImageModerationStatus NewStatus { get; init; }
    public string? Reason { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }

    public ProductImage ProductImage { get; init; } = null!;
    public ApplicationUser AdminUser { get; init; } = null!;
}
