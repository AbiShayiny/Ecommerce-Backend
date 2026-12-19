namespace Ecommerce_Backend.Domain.Entities.Buyer;

public sealed class SavedProduct
{
    private SavedProduct() { }

    public SavedProduct(Guid buyerUserId, int productId, DateTimeOffset savedAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(buyerUserId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        BuyerUserId = buyerUserId;
        ProductId = productId;
        SavedAtUtc = savedAtUtc.ToUniversalTime();
    }

    public Guid BuyerUserId { get; private set; }
    public int ProductId { get; private set; }
    public DateTimeOffset SavedAtUtc { get; private set; }
}
