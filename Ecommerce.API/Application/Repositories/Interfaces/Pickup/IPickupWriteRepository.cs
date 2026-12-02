using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Pickup;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Pickup;

public interface IPickupWriteRepository
{
    Task<PickupWriteResult> ExecuteForOwnedOrderAsync(
        Guid orderId, AuthenticatedJwtAccount account, Func<OrderEntity, PickupWriteResult> update,
        CancellationToken cancellationToken);
}
