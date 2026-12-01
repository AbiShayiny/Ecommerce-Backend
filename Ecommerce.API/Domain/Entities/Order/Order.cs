using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using PaymentEntity = Ecommerce_Backend.Domain.Entities.Payment.Payment;

namespace Ecommerce_Backend.Domain.Entities.Order;

public sealed class Order
{
    private readonly List<OrderItem> _items = [];
    private Order() { }

    // Checkout supplies resolved ownership and the authoritative total.
    internal Order(Guid buyerUserId, int supplierId, decimal total, string currency, PaymentMethod paymentMethod)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(buyerUserId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(supplierId);
        if (total < 0 || total > 9_999_999_999_999_999.99m || decimal.Round(total, 2) != total)
        {
            throw new ArgumentOutOfRangeException(nameof(total));
        }

        ArgumentNullException.ThrowIfNull(currency);
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("Supply a three-letter uppercase currency code.", nameof(currency));
        }

        Id = Guid.NewGuid();
        BuyerUserId = buyerUserId;
        SupplierId = supplierId;
        Total = total;
        Currency = currency;
        PaymentMethod = paymentMethod;
        Payment = new PaymentEntity(paymentMethod, total);
    }

    public Guid Id { get; private set; }
    public Guid BuyerUserId { get; private set; }
    public int SupplierId { get; private set; }
    public decimal Total { get; private set; }
    public string Currency { get; private set; } = null!;
    public PaymentMethod PaymentMethod { get; private set; }
    public OrderPaymentState PaymentState { get; private set; } = OrderPaymentState.AwaitingPayment;
    public PaymentEntity? Payment { get; private set; }
    public Guid? CheckoutKey { get; private set; }
    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

    internal static Order FromCheckout(Guid buyerUserId, int supplierId, string currency,
        PaymentMethod method, Guid checkoutKey, IReadOnlyCollection<OrderItem> items)
    {
        var order = new Order(buyerUserId, supplierId, items.Sum(item => item.LineTotal), currency, method)
        {
            CheckoutKey = checkoutKey
        };
        order._items.AddRange(items);
        return order;
    }

    internal void MarkPaymentConfirmed() => PaymentState = OrderPaymentState.PaymentConfirmed;
}
