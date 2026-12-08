namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingOfferItem
{
    private BiddingOfferItem() { }

    private BiddingOfferItem(long biddingRequestId, long biddingRequestItemId, int quantity,
        decimal unitPrice, decimal lineTotal)
    {
        BiddingRequestId = biddingRequestId;
        BiddingRequestItemId = biddingRequestItemId;
        Quantity = quantity;
        UnitPrice = unitPrice;
        LineTotal = lineTotal;
    }

    public long Id { get; private set; }
    public long BiddingOfferId { get; private set; }
    public long BiddingRequestId { get; private set; }
    public long BiddingRequestItemId { get; private set; }
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal LineTotal { get; private set; }

    internal void ReviseUnitPrice(decimal unitPrice)
    {
        BiddingOffer.ValidateMoney(unitPrice, nameof(unitPrice));
        decimal lineTotal;
        try
        {
            lineTotal = checked(unitPrice * Quantity);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(unitPrice), "The calculated line total is too large.");
        }
        BiddingOffer.ValidateMoney(lineTotal, nameof(lineTotal));
        UnitPrice = unitPrice;
        LineTotal = lineTotal;
    }

    public static BiddingOfferItem Create(
        long biddingRequestId, long biddingRequestItemId, int quantity, decimal unitPrice)
    {
        if (biddingRequestId <= 0) throw new ArgumentOutOfRangeException(nameof(biddingRequestId));
        if (biddingRequestItemId <= 0) throw new ArgumentOutOfRangeException(nameof(biddingRequestItemId));
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity));
        BiddingOffer.ValidateMoney(unitPrice, nameof(unitPrice));

        decimal lineTotal;
        try
        {
            lineTotal = checked(unitPrice * quantity);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(unitPrice), "The calculated line total is too large.");
        }

        BiddingOffer.ValidateMoney(lineTotal, nameof(lineTotal));
        return new BiddingOfferItem(biddingRequestId, biddingRequestItemId, quantity, unitPrice, lineTotal);
    }
}
