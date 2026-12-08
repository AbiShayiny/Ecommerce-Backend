namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingAwardItem
{
    private BiddingAwardItem() { }

    private BiddingAwardItem(long requestId, long requestItemId, long offerId, int supplierId, int quantity,
        decimal unitPrice, decimal lineTotal)
    {
        BiddingRequestId = requestId;
        BiddingRequestItemId = requestItemId;
        BiddingOfferId = offerId;
        SupplierId = supplierId;
        Quantity = quantity;
        UnitPrice = unitPrice;
        LineTotal = lineTotal;
    }

    public long Id { get; private set; }
    public long BiddingAwardId { get; private set; }
    public long BiddingRequestId { get; private set; }
    public long BiddingRequestItemId { get; private set; }
    public long BiddingOfferId { get; private set; }
    public int SupplierId { get; private set; }
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal LineTotal { get; private set; }

    public static BiddingAwardItem Snapshot(long requestId, long requestItemId, long offerId, int supplierId,
        int quantity, decimal unitPrice, decimal lineTotal)
    {
        if (requestId <= 0 || requestItemId <= 0 || offerId <= 0 || supplierId <= 0 || quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity));
        BiddingOffer.ValidateMoney(unitPrice, nameof(unitPrice));
        BiddingOffer.ValidateMoney(lineTotal, nameof(lineTotal));
        if (checked(unitPrice * quantity) != lineTotal)
            throw new ArgumentException("Award line total must equal unit price times quantity.", nameof(lineTotal));
        return new BiddingAwardItem(requestId, requestItemId, offerId, supplierId, quantity, unitPrice, lineTotal);
    }
}
