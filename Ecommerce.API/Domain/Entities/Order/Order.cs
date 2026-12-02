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
    public bool IsPickupEnrolled { get; private set; }
    public string? PickupCollectionAddress { get; private set; }
    public string? PickupCollectionDistrict { get; private set; }
    public string? PickupCollectionInstructions { get; private set; }
    public DateTimeOffset? ReadyAtUtc { get; private set; }
    public DateTimeOffset? CollectedAtUtc { get; private set; }
    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

    internal static Order FromCheckout(Guid buyerUserId, int supplierId, string currency,
        PaymentMethod method, Guid checkoutKey, IReadOnlyCollection<OrderItem> items, OrderPickupSnapshot? pickup)
    {
        var order = new Order(buyerUserId, supplierId, items.Sum(item => item.LineTotal), currency, method)
        {
            CheckoutKey = checkoutKey,
            IsPickupEnrolled = true,
            PickupCollectionAddress = pickup?.Address,
            PickupCollectionDistrict = pickup?.District,
            PickupCollectionInstructions = pickup?.Instructions
        };
        order._items.AddRange(items);
        return order;
    }

    internal void MarkPaymentConfirmed() => PaymentState = OrderPaymentState.PaymentConfirmed;

    internal PickupTransition MarkReadyForPickup(DateTimeOffset now)
    {
        if (ReadyAtUtc.HasValue || CollectedAtUtc.HasValue)
        {
            return PickupTransition.AlreadyApplied;
        }

        if (!IsPickupEnrolled)
        {
            return PickupTransition.PickupHistoryUnknown;
        }

        if (Payment is not { } payment || !HasConsistentPickupPayment(payment))
        {
            return PickupTransition.PaymentRecordInconsistent;
        }

        if (string.IsNullOrWhiteSpace(PickupCollectionAddress) || string.IsNullOrWhiteSpace(PickupCollectionDistrict))
        {
            return PickupTransition.LocationUnavailable;
        }

        if (payment.Method == PaymentMethod.OnlinePaymentAndCollect && payment.Status != PaymentStatus.Paid)
        {
            return PickupTransition.PaymentRequired;
        }

        ReadyAtUtc = now.ToUniversalTime();
        return PickupTransition.Applied;
    }

    internal PickupTransition ConfirmCollection(DateTimeOffset now)
    {
        if (CollectedAtUtc.HasValue)
        {
            return PickupTransition.AlreadyApplied;
        }

        if (!IsPickupEnrolled)
        {
            return PickupTransition.PickupHistoryUnknown;
        }

        if (Payment is not { } payment || !HasConsistentPickupPayment(payment))
        {
            return PickupTransition.PaymentRecordInconsistent;
        }

        if (ReadyAtUtc is not { } readyAt)
        {
            return PickupTransition.NotReady;
        }

        if (payment.Status != PaymentStatus.Paid)
        {
            return PickupTransition.PaymentRequired;
        }

        CollectedAtUtc = (now < readyAt ? readyAt : now).ToUniversalTime();
        return PickupTransition.Applied;
    }

    private bool HasConsistentPickupPayment(PaymentEntity payment) =>
        HasConsistentPickupPayment(PaymentMethod, Total, Currency, PaymentState,
            payment.Method, payment.AmountDue, payment.Status);

    internal static PickupStatus GetPickupStatus(
        bool enrolled, DateTimeOffset? readyAtUtc, DateTimeOffset? collectedAtUtc)
    {
        if (!enrolled)
        {
            return PickupStatus.Unknown;
        }

        if (collectedAtUtc.HasValue)
        {
            return PickupStatus.Collected;
        }

        return readyAtUtc.HasValue ? PickupStatus.ReadyForPickup : PickupStatus.NotReady;
    }

    internal static bool HasConsistentPickupPayment(
        PaymentMethod orderMethod, decimal total, string currency, OrderPaymentState state,
        PaymentMethod method, decimal amountDue, PaymentStatus status) =>
        method == orderMethod && amountDue == total &&
        currency.Length == 3 && currency.All(char.IsAsciiLetterUpper) &&
        ((method, status, state) switch
        {
            (PaymentMethod.OnlinePaymentAndCollect or PaymentMethod.PayOnCollection,
                PaymentStatus.Unpaid, OrderPaymentState.AwaitingPayment) => true,
            (PaymentMethod.OnlinePaymentAndCollect,
                PaymentStatus.PendingSupplierVerification, OrderPaymentState.AwaitingPayment) => true,
            (PaymentMethod.OnlinePaymentAndCollect or PaymentMethod.PayOnCollection,
                PaymentStatus.Paid, OrderPaymentState.PaymentConfirmed) => true,
            _ => false
        });
}

internal sealed record OrderPickupSnapshot(string Address, string District, string? Instructions);

internal enum PickupStatus
{
    Unknown,
    NotReady,
    ReadyForPickup,
    Collected
}

internal enum PickupTransition
{
    Applied,
    AlreadyApplied,
    PickupHistoryUnknown,
    PaymentRecordInconsistent,
    LocationUnavailable,
    PaymentRequired,
    NotReady
}
