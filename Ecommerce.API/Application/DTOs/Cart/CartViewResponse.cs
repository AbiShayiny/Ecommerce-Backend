using Ecommerce_Backend.Application.DTOs.Product;

namespace Ecommerce_Backend.Application.DTOs.Cart;

public sealed record CartViewResponse(
    IReadOnlyList<CartViewItemResponse> Items,
    long TotalQuantity,
    decimal CartTotal,
    string Currency);

public sealed record CartViewItemResponse(
    int ProductId,
    string ProductName,
    PublicProductImageResponse? Image,
    decimal UnitPrice,
    int Quantity,
    int AvailableStock,
    bool IsAvailable,
    int SupplierId,
    string? SupplierBusinessName)
{
    public decimal LineTotal => UnitPrice * Quantity;
}
