namespace Ecommerce_Backend.Application.DTOs.Cart;

public sealed record CartItemResponse(int ProductId, int Quantity, decimal UnitPrice, decimal LineTotal);
