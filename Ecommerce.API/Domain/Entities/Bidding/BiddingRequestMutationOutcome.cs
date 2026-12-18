namespace Ecommerce_Backend.Domain.Entities.Bidding;

/// <summary>Committed with the owning Buyer request transaction; payload contains only replay response data.</summary>
public sealed class BiddingRequestMutationOutcome
{
    private BiddingRequestMutationOutcome() { }
    public BiddingRequestMutationOutcome(int buyerId, string operationType, Guid idempotencyKey,
        string resourceScope, string requestFingerprint, int httpStatusCode, string resultPayload,
        long? resourceId, DateTimeOffset createdAtUtc)
    {
        BuyerId=buyerId; OperationType=operationType; IdempotencyKey=idempotencyKey;
        ResourceScope=resourceScope; RequestFingerprint=requestFingerprint; HttpStatusCode=httpStatusCode;
        ResultPayload=resultPayload; ResourceId=resourceId; CreatedAtUtc=createdAtUtc; CompletedAtUtc=createdAtUtc;
    }
    public long Id { get; private set; }
    public int BuyerId { get; private set; }
    public string OperationType { get; private set; } = null!;
    public Guid IdempotencyKey { get; private set; }
    public string ResourceScope { get; private set; } = null!;
    public string RequestFingerprint { get; private set; } = null!;
    public int HttpStatusCode { get; private set; }
    public string ResultPayload { get; private set; } = null!;
    public long? ResourceId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset CompletedAtUtc { get; private set; }
}
