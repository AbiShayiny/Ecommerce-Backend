namespace Ecommerce_Backend.Domain.Entities.Order;

public sealed class OrderItem
{
    private OrderItem() { }

    internal OrderItem(int productId, string productName, int quantity, decimal unitPrice, int lineNumber = 0)
    {
        ProductId = productId;
        ProductName = productName;
        Quantity = quantity;
        UnitPrice = unitPrice;
        LineTotal = unitPrice * quantity;
        LineNumber = lineNumber;
    }

    public Guid OrderId { get; private set; }
    public int ProductId { get; private set; }
    public int LineNumber { get; private set; }
    public string ProductName { get; private set; } = null!;
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal LineTotal { get; private set; }
}
