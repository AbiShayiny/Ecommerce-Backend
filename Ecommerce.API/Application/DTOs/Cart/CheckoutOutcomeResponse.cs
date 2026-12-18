namespace Ecommerce_Backend.Application.DTOs.Cart;

public sealed record CheckoutOutcomeResponse(string Status, CheckoutResponse? Checkout);
