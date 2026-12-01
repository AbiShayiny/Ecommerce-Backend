using Ecommerce_Backend.Application.DTOs.Order;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Order;

public interface IOrderReadRepository
{
    Task<OrderDetailsResponse?> FindOwnedAsync(Guid orderId, Guid buyerUserId, CancellationToken cancellationToken);
}
