using Ecommerce_Backend.Application.Repositories.Interfaces.Cart;
using Ecommerce_Backend.Domain.Entities.Cart;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Cart;

public sealed class CartRepository(ApplicationDbContext dbContext) : ICartRepository
{
    public async Task<IReadOnlyList<CartItem>> LoadActiveItemsAsync(Guid buyerUserId, CancellationToken cancellationToken) =>
        await dbContext.CartItems.Where(item => item.BuyerUserId == buyerUserId)
            .OrderBy(item => item.ProductId).ToListAsync(cancellationToken);

    public void Consume(IReadOnlyList<CartItem> items) => dbContext.CartItems.RemoveRange(items);
}
