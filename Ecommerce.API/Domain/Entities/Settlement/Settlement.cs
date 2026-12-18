using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Settlement;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;

namespace Ecommerce_Backend.Domain.Entities.Settlement;

public sealed class Settlement
{
    public const decimal CommissionRate = 0.05m;

    private Settlement() { }

    private Settlement(
        Guid orderId, int supplierId, decimal orderAmount, decimal commissionAmount,
        decimal netAmount, string currency, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        OrderId = orderId;
        SupplierId = supplierId;
        OrderAmount = orderAmount;
        CommissionAmount = commissionAmount;
        NetAmount = netAmount;
        Currency = currency;
        Status = SettlementStatus.Pending;
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
    }

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public int SupplierId { get; private set; }
    public decimal OrderAmount { get; private set; }
    public decimal CommissionAmount { get; private set; }
    public decimal NetAmount { get; private set; }
    public string Currency { get; private set; } = null!;
    public SettlementStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ApprovedAtUtc { get; private set; }
    public DateTimeOffset? RejectedAtUtc { get; private set; }
    public DateTimeOffset? PaidAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static Settlement ForPaidCodOrder(OrderEntity order, DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.PaymentMethod != PaymentMethod.PayOnCollection ||
            order.PaymentState != Domain.Enums.Order.OrderPaymentState.PaymentConfirmed ||
            order.Payment is not { Status: PaymentStatus.Paid } payment ||
            payment.Method != order.PaymentMethod || payment.AmountDue != order.Total)
        {
            throw new InvalidOperationException("Only a paid COD order can create a settlement.");
        }

        var commission = decimal.Round(order.Total * CommissionRate, 2, MidpointRounding.AwayFromZero);
        var net = decimal.Round(order.Total - commission, 2, MidpointRounding.AwayFromZero);
        return new Settlement(order.Id, order.SupplierId, order.Total, commission, net, order.Currency, createdAtUtc);
    }

    internal SettlementTransition Approve(DateTimeOffset now)
    {
        if (Status == SettlementStatus.Approved) return SettlementTransition.AlreadyApplied;
        if (Status != SettlementStatus.Pending) return SettlementTransition.InvalidTransition;
        Status = SettlementStatus.Approved;
        ApprovedAtUtc = now.ToUniversalTime();
        return SettlementTransition.Applied;
    }

    internal SettlementTransition Reject(DateTimeOffset now)
    {
        if (Status == SettlementStatus.Rejected) return SettlementTransition.AlreadyApplied;
        if (Status != SettlementStatus.Pending) return SettlementTransition.InvalidTransition;
        Status = SettlementStatus.Rejected;
        RejectedAtUtc = now.ToUniversalTime();
        return SettlementTransition.Applied;
    }

    internal SettlementTransition MarkPaid(DateTimeOffset now)
    {
        if (Status == SettlementStatus.Paid) return SettlementTransition.AlreadyApplied;
        if (Status != SettlementStatus.Approved) return SettlementTransition.InvalidTransition;
        Status = SettlementStatus.Paid;
        PaidAtUtc = now.ToUniversalTime();
        return SettlementTransition.Applied;
    }
}

internal enum SettlementTransition
{
    Applied,
    AlreadyApplied,
    InvalidTransition
}
