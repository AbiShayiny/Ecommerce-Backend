using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Domain.Entities.Order;

public sealed class BiddingOrderItem
{
    private BiddingOrderItem() { }

    private BiddingOrderItem(long awardId, int supplierId, long awardItemId, long offerId,
        long requestItemId, int quantity, decimal unitPrice, decimal lineTotal)
    {
        BiddingAwardId = awardId;
        SupplierId = supplierId;
        BiddingAwardItemId = awardItemId;
        BiddingOfferId = offerId;
        BiddingRequestItemId = requestItemId;
        Quantity = quantity;
        UnitPrice = unitPrice;
        LineTotal = lineTotal;
    }

    public Guid OrderId { get; private set; }
    public long BiddingAwardId { get; private set; }
    public int SupplierId { get; private set; }
    public long BiddingAwardItemId { get; private set; }
    public long BiddingOfferId { get; private set; }
    public long BiddingRequestItemId { get; private set; }
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal LineTotal { get; private set; }

    public static BiddingOrderItem Snapshot(BiddingAwardItem awardItem) => new(
        awardItem.BiddingAwardId, awardItem.SupplierId, awardItem.Id, awardItem.BiddingOfferId,
        awardItem.BiddingRequestItemId, awardItem.Quantity, awardItem.UnitPrice, awardItem.LineTotal);
}
