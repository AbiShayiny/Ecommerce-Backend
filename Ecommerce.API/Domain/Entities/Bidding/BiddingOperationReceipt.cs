namespace Ecommerce_Backend.Domain.Entities.Bidding;

/// <summary>Durable evidence that a buyer's award operation committed.</summary>
public sealed class BiddingOperationReceipt
{
    public Guid OperationId { get; set; }
    public Guid BuyerUserId { get; set; }
    public Guid? SupplierUserId { get; set; }
    public long BiddingRequestId { get; set; }
    public byte[] RequestHash { get; set; } = [];
    public Guid? AwardId { get; set; }
    public string Action { get; set; } = "award";
    public string? ResponseJson { get; set; }
    public DateTimeOffset CompletedAtUtc { get; set; }
}
