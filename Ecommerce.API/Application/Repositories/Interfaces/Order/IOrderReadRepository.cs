using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Order;

public interface IOrderReadRepository
{
    Task<OrderDetailsResponse?> FindOwnedAsync(Guid orderId, Guid buyerUserId, CancellationToken cancellationToken);

    Task<(IReadOnlyList<BuyerOrderSummary> Items, int TotalCount)> ListOwnedAsync(
        Guid buyerUserId, BuyerOrderHistoryQuery query, CancellationToken cancellationToken);

    Task<int?> FindEligibleSupplierIdAsync(Guid userId, long tokenVersion, CancellationToken cancellationToken);

    Task<(IReadOnlyList<SupplierOrderSummary> Items, int TotalCount)> ListSupplierOwnedAsync(
        int supplierId, BuyerOrderHistoryQuery query, CancellationToken cancellationToken);

    Task<SupplierOrderDetailsResponse?> FindSupplierOwnedAsync(
        Guid orderId, int supplierId, CancellationToken cancellationToken);

    Task<PickupOrderDetails?> FindOwnedPickupAsync(Guid orderId, Guid buyerUserId, CancellationToken cancellationToken);
}

public sealed record PickupOrderDetails(
    Guid OrderId, string SupplierBusinessName, decimal Total, string Currency, PaymentMethod PaymentMethod,
    OrderPaymentState PaymentState, OrderPaymentDetailsResponse? Payment, bool IsPickupEnrolled,
    string? Address, string? District, string? Instructions, DateTimeOffset? ReadyAtUtc, DateTimeOffset? CollectedAtUtc);
