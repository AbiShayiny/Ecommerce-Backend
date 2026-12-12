namespace Ecommerce_Backend.Domain.Entities.Buyer;

public sealed class SavedProduct
{
    public int BuyerId { get; set; }
    public int ProductId { get; set; }
    public DateTime SavedAtUtc { get; set; }
}
