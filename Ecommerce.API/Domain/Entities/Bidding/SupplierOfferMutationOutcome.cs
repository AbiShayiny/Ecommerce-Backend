namespace Ecommerce_Backend.Domain.Entities.Bidding;

/// <summary>Persisted atomically with a Supplier's successful offer submission.</summary>
public sealed class SupplierOfferMutationOutcome
{
    private SupplierOfferMutationOutcome() { }

    public SupplierOfferMutationOutcome(int supplierId, string operationType, Guid idempotencyKey,
        string resourceScope, string requestFingerprint, int httpStatusCode, string resultPayload,
        long offerId, DateTimeOffset createdAtUtc)
    {
        SupplierId = supplierId;
        OperationType = operationType;
        IdempotencyKey = idempotencyKey;
        ResourceScope = resourceScope;
        RequestFingerprint = requestFingerprint;
        HttpStatusCode = httpStatusCode;
        ResultPayload = resultPayload;
        OfferId = offerId;
        CreatedAtUtc = createdAtUtc;
        CompletedAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }
    public int SupplierId { get; private set; }
    public string OperationType { get; private set; } = null!;
    public Guid IdempotencyKey { get; private set; }
    public string ResourceScope { get; private set; } = null!;
    public string RequestFingerprint { get; private set; } = null!;
    public int HttpStatusCode { get; private set; }
    public string ResultPayload { get; private set; } = null!;
    public long OfferId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset CompletedAtUtc { get; private set; }
}
