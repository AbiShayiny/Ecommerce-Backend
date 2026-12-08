using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Entities.Bidding;
using PaymentEntity = Ecommerce_Backend.Domain.Entities.Payment.Payment;

namespace Ecommerce_Backend.Domain.Entities.Order;

public sealed class Order
{
    private readonly List<OrderItem> _items = [];
    private readonly List<BiddingOrderItem> _biddingItems = [];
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
    public long? BiddingAwardId { get; private set; }
    // EF alternate keys cannot contain null. Normal orders use zero for this key component.
    internal long BiddingAwardKey { get; private set; }
    public bool IsPickupEnrolled { get; private set; }
    public string? PickupCollectionAddress { get; private set; }
    public string? PickupCollectionDistrict { get; private set; }
    public string? PickupCollectionInstructions { get; private set; }
    public DateTimeOffset? CreatedAtUtc { get; private set; }
    public DateTimeOffset? PreparingAtUtc { get; private set; }
    public DateTimeOffset? ReadyAtUtc { get; private set; }
    public DateTimeOffset? CollectedAtUtc { get; private set; }
    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();
    public IReadOnlyCollection<BiddingOrderItem> BiddingItems => _biddingItems.AsReadOnly();

    internal static Order FromCheckout(Guid buyerUserId, int supplierId, string currency,
        PaymentMethod method, Guid checkoutKey, IReadOnlyCollection<OrderItem> items, OrderPickupSnapshot? pickup,
        DateTimeOffset placedAt)
    {
        var order = new Order(buyerUserId, supplierId, items.Sum(item => item.LineTotal), currency, method)
        {
            CheckoutKey = checkoutKey,
            CreatedAtUtc = placedAt.ToUniversalTime(),
            IsPickupEnrolled = true,
            PickupCollectionAddress = pickup?.Address,
            PickupCollectionDistrict = pickup?.District,
            PickupCollectionInstructions = pickup?.Instructions
        };
        order._items.AddRange(items);
        return order;
    }

    internal static Order FromBiddingAward(Guid buyerUserId, int supplierId, long awardId,
        string currency, PaymentMethod method, IReadOnlyCollection<BiddingOrderItem> items,
        OrderPickupSnapshot pickup, DateTimeOffset placedAt)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(pickup);
        if (awardId <= 0 || items.Count == 0 || items.Any(item => item.SupplierId != supplierId || item.BiddingAwardId != awardId))
            throw new ArgumentException("Bidding order items must belong to this award and Supplier.", nameof(items));
        decimal total;
        try { total = items.Aggregate(0m, (sum, item) => checked(sum + item.LineTotal)); }
        catch (OverflowException) { throw new ArgumentOutOfRangeException(nameof(items), "Bidding order total overflowed."); }
        if (total <= 0 || total > 9_999_999_999_999_999.99m || decimal.Round(total, 2) != total)
            throw new ArgumentOutOfRangeException(nameof(items), "Bidding order total is invalid.");

        var order = new Order(buyerUserId, supplierId, total, currency, method)
        {
            BiddingAwardId = awardId,
            BiddingAwardKey = awardId,
            CreatedAtUtc = placedAt.ToUniversalTime(),
            IsPickupEnrolled = true,
            PickupCollectionAddress = pickup.Address,
            PickupCollectionDistrict = pickup.District,
            PickupCollectionInstructions = pickup.Instructions
        };
        order._biddingItems.AddRange(items);
        return order;
    }

    internal void MarkPaymentConfirmed() => PaymentState = OrderPaymentState.PaymentConfirmed;

    internal PreparationTransition StartPreparing(DateTimeOffset now)
    {
        var progress = GetFulfillmentProgress(IsPickupEnrolled, PreparingAtUtc, ReadyAtUtc, CollectedAtUtc);
        if (progress == FulfillmentProgress.Unknown)
        {
            return PreparationTransition.PickupHistoryUnknown;
        }

        if (Payment is not { } payment || !HasConsistentPickupPayment(payment))
        {
            return PreparationTransition.PaymentRecordInconsistent;
        }

        if (progress is FulfillmentProgress.ReadyForCollection or FulfillmentProgress.Collected)
        {
            return PreparationTransition.InvalidFulfillmentTransition;
        }

        if (progress == FulfillmentProgress.Preparing)
        {
            return PreparationTransition.AlreadyApplied;
        }

        PreparingAtUtc = AtOrAfter(now, CreatedAtUtc);
        return PreparationTransition.Applied;
    }

    internal static FulfillmentProgress GetFulfillmentProgress(
        bool enrolled, DateTimeOffset? preparing, DateTimeOffset? ready, DateTimeOffset? collected) =>
        (collected.HasValue, ready.HasValue, preparing.HasValue, enrolled) switch
        {
            (true, _, _, _) => FulfillmentProgress.Collected,
            (_, true, _, _) => FulfillmentProgress.ReadyForCollection,
            (_, _, true, _) => FulfillmentProgress.Preparing,
            (_, _, _, true) => FulfillmentProgress.Received,
            _ => FulfillmentProgress.Unknown
        };

    private static DateTimeOffset AtOrAfter(DateTimeOffset now, DateTimeOffset? earliest) =>
        (earliest is { } timestamp && timestamp > now ? timestamp : now).ToUniversalTime();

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

        ReadyAtUtc = AtOrAfter(now, PreparingAtUtc ?? CreatedAtUtc);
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

    internal bool HasVerifiedReviewPurchase() =>
        Payment is { Status: PaymentStatus.Paid } payment &&
        HasConsistentPickupPayment(payment) &&
        GetPickupStatus(IsPickupEnrolled, ReadyAtUtc, CollectedAtUtc) == PickupStatus.Collected;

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

internal enum FulfillmentProgress
{
    Unknown,
    Received,
    Preparing,
    ReadyForCollection,
    Collected
}

internal enum PreparationTransition
{
    Applied,
    AlreadyApplied,
    PickupHistoryUnknown,
    PaymentRecordInconsistent,
    InvalidFulfillmentTransition
}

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
