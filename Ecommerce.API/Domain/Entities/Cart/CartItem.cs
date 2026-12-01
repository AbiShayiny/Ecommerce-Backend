namespace Ecommerce_Backend.Domain.Entities.Cart;

public sealed class CartItem
{
    public CartItem(Guid buyerUserId, int productId, int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(buyerUserId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        BuyerUserId = buyerUserId;
        ProductId = productId;
        Quantity = quantity;
    }

    public Guid BuyerUserId { get; private set; }
    public int ProductId { get; private set; }
    public int Quantity { get; private set; }

    internal void SetQuantity(int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        Quantity = quantity;
    }
}
