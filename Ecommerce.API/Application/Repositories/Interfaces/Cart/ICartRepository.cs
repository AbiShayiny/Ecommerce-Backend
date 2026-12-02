using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.Services.Interfaces.Cart;
using Ecommerce_Backend.Domain.Entities.Cart;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Cart;

public interface ICartRepository
{
    // The caller holds the Buyer lock and a serializable transaction until consumption commits.
    Task<IReadOnlyList<CartItem>> LoadActiveItemsAsync(Guid buyerUserId, CancellationToken cancellationToken);
    void Consume(IReadOnlyList<CartItem> items);

    Task<IReadOnlyList<CartViewItemResponse>> ViewItemsAsync(Guid buyerUserId, CancellationToken cancellationToken);

    Task<AddCartItemResult> AddItemAsync(
        Guid buyerUserId, AddCartItemRequest request, CancellationToken cancellationToken);

    Task<AddCartItemResult> UpdateItemAsync(
        Guid buyerUserId, int productId, int quantity, CancellationToken cancellationToken);

    Task<RemoveCartItemStatus> RemoveItemAsync(Guid buyerUserId, int productId, CancellationToken cancellationToken);
}
