using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Payment;

public interface IPaymentRepository
{
    // Serialize updates for an order and hold the supplier approval read until commit.
    Task<TResult> ExecuteForOrderAsync<TResult>(
        Guid orderId, Guid? supplierUserId, Func<OrderEntity?, SupplierEntity?, TResult> update,
        CancellationToken cancellationToken);
}
