using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.DTOs.Cart;

public sealed record CheckoutResponse(
    decimal Total,
    string Currency,
    PaymentMethod PaymentMethod,
    IReadOnlyList<CheckoutOrderResponse> Orders);

public sealed record CheckoutOrderResponse(
    Guid OrderId,
    int SupplierId,
    decimal Total,
    string Currency,
    PaymentMethod PaymentMethod,
    PaymentStatus PaymentStatus);
