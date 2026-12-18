using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.Services.Interfaces.Cart;
using Ecommerce_Backend.Domain.Entities.Cart;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.Services.Implementations.Cart;

internal static class CheckoutOutcomeSnapshot
{
    private static readonly JsonSerializerOptions ReadOptions = new() { RespectRequiredConstructorParameters = true };
    // V1 covers the explicit request only; it does not fingerprint the server-side cart.
    internal static string Fingerprint(PaymentMethod method) => $"v1:payment:{(int)method}";

    internal static CheckoutOutcome Create(Guid buyer, Guid key, CheckoutResponse response) =>
        new(buyer, key, Fingerprint(response.PaymentMethod), JsonSerializer.Serialize(response), DateTimeOffset.UtcNow);

    internal static CheckoutResult ResolveRetry(CheckoutOutcome outcome, CheckoutResponse? verified, PaymentMethod requested) =>
        verified is not null && outcome.RequestFingerprint == Fingerprint(requested)
            ? new(CheckoutStatus.Succeeded, verified)
            : new(CheckoutStatus.OutcomeUnresolved);

    internal static CheckoutResponse? Read(CheckoutOutcome outcome)
    {
        try
        {
            var value = JsonSerializer.Deserialize<CheckoutResponse>(outcome.ResponseJson, ReadOptions);
            if (value is null || value.Orders is not { Count: > 0 } || value.Total < 0 ||
                value.Currency is not { Length: 3 } || !value.Currency.All(char.IsAsciiLetterUpper) ||
                value.PaymentMethod is not (PaymentMethod.OnlinePaymentAndCollect or PaymentMethod.PayOnCollection) ||
                outcome.RequestFingerprint != Fingerprint(value.PaymentMethod) ||
                value.Orders.Any(order => order is null || order.OrderId == Guid.Empty || order.SupplierId <= 0 ||
                    order.Total < 0 || order.Currency != value.Currency || order.PaymentMethod != value.PaymentMethod ||
                    order.PaymentStatus != PaymentStatus.Unpaid) ||
                value.Orders.Select(order => order.OrderId).Distinct().Count() != value.Orders.Count ||
                value.Orders.Select(order => order.SupplierId).Distinct().Count() != value.Orders.Count ||
                value.Orders.Sum(order => order.Total) != value.Total)
                return null;
            return value;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or OverflowException or ArgumentNullException)
        {
            return null;
        }
    }
}
