using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;

namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingAward
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required long BiddingRequestId { get; init; }
    public required Guid AwardedByUserId { get; init; }
    public required DateTimeOffset AwardedAtUtc { get; init; }
    public required decimal MerchandiseTotal { get; init; }
    public required string Currency { get; init; }
    public ICollection<BiddingAwardItem> Items { get; } = new List<BiddingAwardItem>();
    public ICollection<BiddingOrderLink> Orders { get; } = new List<BiddingOrderLink>();
}

public sealed class BiddingAwardItem
{
    public Guid BiddingAwardId { get; private set; }
    public required long BiddingRequestItemId { get; init; }
    public required long SupplierBidId { get; init; }
    public required long SupplierBidItemId { get; init; }
    public required int RevisionNumber { get; init; }
    public required int SupplierId { get; init; }
    public required int ProductId { get; init; }
    public required string ProductName { get; init; }
    public required int Quantity { get; init; }
    public required decimal UnitPrice { get; init; }
    public required decimal LineTotal { get; init; }
}

public sealed class BiddingOrderLink
{
    public Guid BiddingAwardId { get; private set; }
    public required int SupplierId { get; init; }
    public required string SupplierBusinessName { get; init; }
    public required Guid OrderId { get; init; }
    public OrderEntity Order { get; init; } = null!;
}
