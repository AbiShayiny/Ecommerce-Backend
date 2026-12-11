using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Repositories.Interfaces.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.Services.Implementations;

public sealed class OrderReadService(IOrderReadRepository repository)
{
    public async Task<OrderDetailsResponse?> FindOwnedAsync(
        Guid orderId, Guid buyerUserId, CancellationToken cancellationToken)
    {
        var order = await repository.FindOwnedAsync(orderId, buyerUserId, cancellationToken);
        if (order?.Payment is not { } payment)
        {
            return order;
        }

        var instructions = (payment.Method, payment.Status) switch
        {
            (_, PaymentStatus.Paid) => new PaymentInstructionsResponse("Payment has been confirmed."),
            (PaymentMethod.OnlinePaymentAndCollect, PaymentStatus.Unpaid) => new(
                "Use approved Supplier payment instructions to make the transfer. Transfer details are unavailable here. "
                + "After transferring, submit the transaction reference. The Supplier verifies actual receipt of funds.",
                $"/api/orders/{order.OrderId:D}/payment/submission"),
            (PaymentMethod.OnlinePaymentAndCollect, PaymentStatus.PendingSupplierVerification) => new(
                "The submitted payment reference is awaiting Supplier verification."),
            (PaymentMethod.PayOnCollection, PaymentStatus.Unpaid) => new(
                "Pay when you collect the order. The owning Supplier confirms receipt."),
            _ => new("Payment instructions are unavailable for the current payment state.")
        };

        return order with { PaymentInstructions = instructions };
    }
}
