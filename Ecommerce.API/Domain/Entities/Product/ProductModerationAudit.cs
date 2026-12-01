using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Domain.Entities.Product;

public sealed class ProductModerationAudit
{
    public Guid Id { get; init; }
    public int ProductId { get; init; }
    public Guid ActorUserId { get; init; }
    public ProductModerationStatus PreviousStatus { get; init; }
    public ProductModerationStatus NewStatus { get; init; }
    public string? Reason { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
}
