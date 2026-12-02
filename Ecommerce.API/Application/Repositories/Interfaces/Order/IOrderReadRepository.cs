using Ecommerce_Backend.Application.DTOs.Order;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Order;

public interface IOrderReadRepository
{
    Task<OrderDetailsResponse?> FindOwnedAsync(Guid orderId, Guid buyerUserId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<BuyerOrderSummary> Items, int TotalCount)> ListOwnedAsync(
        Guid buyerUserId, BuyerOrderHistoryQuery query, CancellationToken cancellationToken);

    Task<int?> FindEligibleSupplierIdAsync(Guid userId, long tokenVersion, CancellationToken cancellationToken);

    Task<(IReadOnlyList<SupplierOrderSummary> Items, int TotalCount)> ListSupplierOwnedAsync(
        int supplierId, BuyerOrderHistoryQuery query, CancellationToken cancellationToken);
}
