namespace Ecommerce_Backend.Domain.Entities.Cart;

public sealed class Cart
{
    public Cart(Guid buyerUserId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(buyerUserId, Guid.Empty);
        BuyerUserId = buyerUserId;
    }

    public Guid BuyerUserId { get; private set; }
}
