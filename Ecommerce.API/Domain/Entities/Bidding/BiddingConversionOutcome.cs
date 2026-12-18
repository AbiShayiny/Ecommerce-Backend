namespace Ecommerce_Backend.Domain.Entities.Bidding;

/// <summary>Stored in the same serializable transaction as the generated Orders.</summary>
public sealed class BiddingConversionOutcome
{
    private BiddingConversionOutcome() { }

    public BiddingConversionOutcome(Guid buyerUserId, Guid idempotencyKey, long requestId,
        string requestFingerprint, string responseJson, DateTimeOffset createdAtUtc)
    {
        BuyerUserId = buyerUserId;
        IdempotencyKey = idempotencyKey;
        RequestId = requestId;
        RequestFingerprint = requestFingerprint;
        ResponseJson = responseJson;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid BuyerUserId { get; private set; }
    public Guid IdempotencyKey { get; private set; }
    public long RequestId { get; private set; }
    public string RequestFingerprint { get; private set; } = null!;
    public string ResponseJson { get; private set; } = null!;
    public DateTimeOffset CreatedAtUtc { get; private set; }
}
