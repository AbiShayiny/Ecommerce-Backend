using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Entities.Settlement;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Settlement;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SettlementDomainTests
{
    [Fact]
    public void PaidCodOrderCreatesOnePendingSettlementAtFivePercent()
    {
        var order = NewOrder(PaymentMethod.PayOnCollection, 100.01m);
        ConfirmPayment(order);

        var settlement = Settlement.ForPaidCodOrder(order, DateTimeOffset.UtcNow);

        Assert.Equal(order.Id, settlement.OrderId);
        Assert.Equal(100.01m, settlement.OrderAmount);
        Assert.Equal(5.00m, settlement.CommissionAmount);
        Assert.Equal(95.01m, settlement.NetAmount);
        Assert.Equal(SettlementStatus.Pending, settlement.Status);
    }

    [Fact]
    public void UnpaidCodOrderCannotCreateSettlement()
    {
        var order = NewOrder(PaymentMethod.PayOnCollection, 100m);

        Assert.Throws<InvalidOperationException>(() => Settlement.ForPaidCodOrder(order, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void OnlinePaymentCannotCreateSettlement()
    {
        var order = NewOrder(PaymentMethod.OnlinePaymentAndCollect, 100m);
        order.Payment!.SubmitTransactionReference("TXN-1");
        order.Payment.ConfirmReceipt(Guid.NewGuid(), DateTimeOffset.UtcNow);
        order.MarkPaymentConfirmed();

        Assert.Throws<InvalidOperationException>(() => Settlement.ForPaidCodOrder(order, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void SettlementTransitionsOnlyFollowPendingApprovedPaidFlow()
    {
        var order = NewOrder(PaymentMethod.PayOnCollection, 100m);
        ConfirmPayment(order);
        var settlement = Settlement.ForPaidCodOrder(order, DateTimeOffset.UtcNow);

        Assert.Equal(SettlementTransition.Applied, settlement.Approve(DateTimeOffset.UtcNow));
        Assert.Equal(SettlementTransition.AlreadyApplied, settlement.Approve(DateTimeOffset.UtcNow));
        Assert.Equal(SettlementTransition.Applied, settlement.MarkPaid(DateTimeOffset.UtcNow));
        Assert.Equal(SettlementTransition.AlreadyApplied, settlement.MarkPaid(DateTimeOffset.UtcNow));
        Assert.Equal(SettlementStatus.Paid, settlement.Status);
        Assert.Equal(SettlementTransition.InvalidTransition, settlement.Reject(DateTimeOffset.UtcNow));
    }

    private static void ConfirmPayment(Order order)
    {
        order.Payment!.ConfirmReceipt(Guid.NewGuid(), DateTimeOffset.UtcNow);
        order.MarkPaymentConfirmed();
    }

    private static Order NewOrder(PaymentMethod method, decimal total) =>
        Order.FromCheckout(Guid.NewGuid(), 10, "LKR", method, Guid.NewGuid(),
            [new OrderItem(1, "Synthetic electronics", 1, total)], null, DateTimeOffset.UtcNow);
}
