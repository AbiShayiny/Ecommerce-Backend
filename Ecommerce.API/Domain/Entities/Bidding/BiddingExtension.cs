namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingExtension
{
    private BiddingExtension() { }

    internal BiddingExtension(long requestId, int extensionNumber, DateTimeOffset previousEndAtUtc,
        DateTimeOffset newEndAtUtc, int extensionMinutes, string reason, int buyerId, DateTimeOffset createdAtUtc)
    {
        BiddingRequestId = requestId;
        ExtensionNumber = extensionNumber;
        PreviousEndAtUtc = previousEndAtUtc;
        NewEndAtUtc = newEndAtUtc;
        ExtensionMinutes = extensionMinutes;
        Reason = reason;
        ExtendedByBuyerId = buyerId;
        CreatedAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }
    public long BiddingRequestId { get; private set; }
    public int ExtensionNumber { get; private set; }
    public DateTimeOffset PreviousEndAtUtc { get; private set; }
    public DateTimeOffset NewEndAtUtc { get; private set; }
    public int ExtensionMinutes { get; private set; }
    public string Reason { get; private set; } = null!;
    public int ExtendedByBuyerId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
}
