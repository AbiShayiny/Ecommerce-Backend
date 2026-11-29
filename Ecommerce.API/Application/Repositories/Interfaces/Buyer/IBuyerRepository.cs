using BuyerEntity = Ecommerce_Backend.Domain.Entities.Buyer.Buyer;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;

public interface IBuyerRepository
{
    Task AddAsync(BuyerEntity buyer, CancellationToken cancellationToken = default);
}
