using Ecommerce_Backend.Application.DTOs.Pickup;
using Ecommerce_Backend.Application.Repositories.Interfaces.Order;
using Ecommerce_Backend.Application.Services.Interfaces.Pickup;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.Services.Implementations.Pickup;

public sealed class PickupReadService(IOrderReadRepository orders) : IPickupReadService
{
    public async Task<PickupReadResult> FindOwnedAsync(
        Guid orderId, Guid buyerUserId, CancellationToken cancellationToken)
    {
        var order = await orders.FindOwnedPickupAsync(orderId, buyerUserId, cancellationToken);
        if (order is null)
        {
            return new(null);
        }

        if (order.Payment is not { } payment ||
            !Order.HasConsistentPickupPayment(order.PaymentMethod, order.Total, order.Currency, order.PaymentState,
                payment.Method, payment.AmountDue, payment.Status))
        {
            return new(null, PaymentRecordInconsistent: true);
        }

        var pickupStatus = Order.GetPickupStatus(order.IsPickupEnrolled, order.ReadyAtUtc, order.CollectedAtUtc);
        var onlinePaymentGate = (payment.Method, payment.Status) switch
        {
            (PaymentMethod.OnlinePaymentAndCollect, PaymentStatus.Unpaid) => "AwaitingPayment",
            (PaymentMethod.OnlinePaymentAndCollect, PaymentStatus.PendingSupplierVerification) => "AwaitingSupplierVerification",
            _ => null
        };
        var hasLocation = order.Address is not null && order.District is not null;
        var location = order.IsPickupEnrolled && hasLocation && onlinePaymentGate is null
            ? new PickupCollectionLocationResponse(order.Address!, order.District!)
            : null;
        var payAtPickup = payment.Method == PaymentMethod.PayOnCollection && payment.Status == PaymentStatus.Unpaid;
        var instructions = location is null ? null : order.Instructions;
        if (payAtPickup)
        {
            instructions = string.IsNullOrWhiteSpace(instructions)
                ? "Pay when you collect."
                : $"{instructions} Pay when you collect.";
        }

        var reasons = GetReasons(pickupStatus, onlinePaymentGate, hasLocation, payAtPickup);
        var ready = pickupStatus == PickupStatus.ReadyForPickup;
        return new(new PickupDetailsResponse(
            order.OrderId, order.SupplierBusinessName, order.PaymentState.ToString(),
            new(payment.Method.ToString(), payment.Status.ToString(), payment.AmountDue, order.Currency,
                payment.ConfirmedAtUtc?.UtcDateTime),
            pickupStatus.ToString(), location, instructions,
            new(ready && location is not null, ready && payment.Status == PaymentStatus.Paid, reasons),
            order.IsPickupEnrolled ? order.ReadyAtUtc?.UtcDateTime : null,
            order.IsPickupEnrolled ? order.CollectedAtUtc?.UtcDateTime : null));
    }

    private static IReadOnlyList<string> GetReasons(
        PickupStatus status, string? onlinePaymentGate, bool hasLocation, bool payAtPickup)
    {
        if (status == PickupStatus.Unknown)
        {
            return ["PickupHistoryUnknown"];
        }

        if (status == PickupStatus.Collected)
        {
            return ["AlreadyCollected"];
        }

        var reasons = new List<string>();
        if (onlinePaymentGate is not null)
        {
            reasons.Add(onlinePaymentGate);
        }

        if (!hasLocation)
        {
            reasons.Add("LocationUnavailable");
        }

        if (status == PickupStatus.NotReady)
        {
            reasons.Add("NotReady");
        }

        if (payAtPickup)
        {
            reasons.Add("PaymentDueAtPickup");
        }

        return reasons;
    }
}
