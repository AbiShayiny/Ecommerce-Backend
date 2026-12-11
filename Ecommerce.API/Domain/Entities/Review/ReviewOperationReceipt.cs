namespace Ecommerce_Backend.Domain.Entities.Review;

// Retained independently of Review so that a successful deletion remains discoverable.
public sealed class ReviewOperationReceipt
{
    public Guid OperationId { get; set; }
    public Guid BuyerUserId { get; set; }
    public byte[] RequestHash { get; set; } = [];
    public string Action { get; set; } = string.Empty;
    public Guid OrderId { get; set; }
    public int ProductId { get; set; }
    public long ReviewId { get; set; }
    public long? VersionTicks { get; set; }
    public DateTimeOffset CompletedAtUtc { get; set; }
}
