using Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;
using Ecommerce_Backend.Infrastructure.Data;
using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Buyer;

public sealed class BuyerRepository(ApplicationDbContext dbContext) : IBuyerRepository
{
    public async Task AddAsync(
        BuyerEntity buyer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(buyer);

        await dbContext.Buyers.AddAsync(buyer, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
