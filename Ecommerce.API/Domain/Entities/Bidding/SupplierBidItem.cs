namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class SupplierBidItem
{
    public long Id { get; private set; }
    public long SupplierBidId { get; private set; }
    public long BiddingRequestItemId { get; init; }
    public int ProductId { get; init; }
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
    public decimal LineTotal { get; init; }
    public int WarrantyMonths { get; init; }
    public int DeliveryDays { get; init; }
    public string? Specifications { get; init; }
    public string? Terms { get; init; }
}
