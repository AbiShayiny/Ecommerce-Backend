namespace Ecommerce_Backend.Domain.Entities.Cart;

// Created only with the supplier orders, in their transaction; never updated.
public sealed class CheckoutOutcome
{
    private CheckoutOutcome() { }

    internal CheckoutOutcome(Guid buyerUserId, Guid key, string fingerprint, string responseJson, DateTimeOffset createdAtUtc)
    {
        BuyerUserId = buyerUserId;
        CheckoutKey = key;
        RequestFingerprint = fingerprint;
        ResponseJson = responseJson;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid BuyerUserId { get; private set; }
    public Guid CheckoutKey { get; private set; }
    public string RequestFingerprint { get; private set; } = null!;
    public string ResponseJson { get; private set; } = null!;
    public DateTimeOffset CreatedAtUtc { get; private set; }
}
