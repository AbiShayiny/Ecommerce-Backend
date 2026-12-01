using Ecommerce_Backend.Application.DTOs.Cart;

namespace Ecommerce_Backend.Application.Services.Interfaces.Cart;

public interface ICartService
{
    Task<CartViewResponse> ViewAsync(Guid buyerUserId, CancellationToken cancellationToken);

    Task<AddCartItemResult> AddItemAsync(
        Guid buyerUserId, AddCartItemRequest request, CancellationToken cancellationToken);

    Task<AddCartItemResult> UpdateItemAsync(
        Guid buyerUserId, int productId, UpdateCartItemRequest request, CancellationToken cancellationToken);

    Task<RemoveCartItemStatus> RemoveItemAsync(Guid buyerUserId, int productId, CancellationToken cancellationToken);
}

public enum AddCartItemStatus
{
    Succeeded,
    InvalidRequest,
    IneligibleBuyer,
    ProductNotFound,
    ProductUnavailable,
    InsufficientStock,
    CartItemNotFound
}

public sealed record AddCartItemResult(AddCartItemStatus Status, CartItemResponse? Item = null);

public enum RemoveCartItemStatus
{
    Succeeded,
    InvalidProductId,
    IneligibleBuyer,
    CartItemNotFound
}
