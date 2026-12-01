using Ecommerce_Backend.Domain.Entities.Cart;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Cart;

public interface ICartRepository
{
    // The caller holds the Buyer lock and a serializable transaction until consumption commits.
    Task<IReadOnlyList<CartItem>> LoadActiveItemsAsync(Guid buyerUserId, CancellationToken cancellationToken);
    void Consume(IReadOnlyList<CartItem> items);
}
