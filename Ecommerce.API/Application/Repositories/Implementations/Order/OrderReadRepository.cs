using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Repositories.Interfaces.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Order;

public sealed class OrderReadRepository(ApplicationDbContext dbContext) : IOrderReadRepository
{
    public async Task<OrderDetailsResponse?> FindOwnedAsync(
        Guid orderId, Guid buyerUserId, CancellationToken cancellationToken)
    {
        var details = await OwnedDetails(orderId, buyerUserId).SingleOrDefaultAsync(cancellationToken);
        if (details is null) return null;
        var biddingItems = await dbContext.Set<Ecommerce_Backend.Domain.Entities.Order.BiddingOrderItem>().AsNoTracking()
            .Where(item => item.OrderId == orderId).OrderBy(item => item.BiddingRequestItemId)
            .Select(item => new BiddingOrderItemResponse(item.BiddingAwardItemId, item.BiddingOfferId,
                item.BiddingRequestItemId, item.Quantity, item.UnitPrice, item.LineTotal))
            .ToListAsync(cancellationToken);
        return details with { BiddingItems = biddingItems };
    }

    public async Task<(IReadOnlyList<BuyerOrderSummary> Items, int TotalCount)> ListOwnedAsync(
        Guid buyerUserId, BuyerOrderHistoryQuery query, CancellationToken cancellationToken)
    {
        var orders = Filter(dbContext.Orders.AsNoTracking().Where(order => order.BuyerUserId == buyerUserId), query);
        var summaries = from order in orders
                        join supplier in dbContext.Suppliers on order.SupplierId equals supplier.Id
                        orderby order.Id
                        select new BuyerOrderSummary(
                            order.Id, supplier.BusinessName, order.Total, order.Currency, order.PaymentState,
                            order.PaymentMethod, order.Payment == null ? (PaymentStatus?)null : order.Payment.Status,
                            order.CreatedAtUtc.HasValue ? order.CreatedAtUtc.Value.UtcDateTime : null,
                            OrderEntity.GetFulfillmentProgress(order.IsPickupEnrolled, order.PreparingAtUtc, order.ReadyAtUtc, order.CollectedAtUtc).ToString(),
                            order.PreparingAtUtc.HasValue ? order.PreparingAtUtc.Value.UtcDateTime : null,
                            order.ReadyAtUtc.HasValue ? order.ReadyAtUtc.Value.UtcDateTime : null,
                            order.CollectedAtUtc.HasValue ? order.CollectedAtUtc.Value.UtcDateTime : null);
        return await ReadPageAsync(orders, summaries, query, cancellationToken);
    }

    public Task<int?> FindEligibleSupplierIdAsync(Guid userId, long tokenVersion, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        return dbContext.Suppliers.AsNoTracking()
            .Where(supplier => supplier.ApplicationUserId == userId && supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                supplier.ApplicationUser.IsActive && supplier.ApplicationUser.TokenVersion == tokenVersion &&
                (!supplier.ApplicationUser.LockoutEnabled || supplier.ApplicationUser.LockoutEnd == null ||
                    supplier.ApplicationUser.LockoutEnd < now))
            .Select(supplier => (int?)supplier.Id).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<(IReadOnlyList<SupplierOrderSummary> Items, int TotalCount)> ListSupplierOwnedAsync(
        int supplierId, BuyerOrderHistoryQuery query, CancellationToken cancellationToken)
    {
        var orders = Filter(dbContext.Orders.AsNoTracking().Where(order => order.SupplierId == supplierId), query);
        var summaries = orders.OrderBy(order => order.Id).Select(order => new SupplierOrderSummary(
            order.Id, order.Total, order.Currency, order.PaymentState, order.PaymentMethod,
            order.Payment == null ? null : order.Payment.Status,
            order.CreatedAtUtc.HasValue ? order.CreatedAtUtc.Value.UtcDateTime : null,
            OrderEntity.GetFulfillmentProgress(order.IsPickupEnrolled, order.PreparingAtUtc, order.ReadyAtUtc, order.CollectedAtUtc).ToString(),
            order.PreparingAtUtc.HasValue ? order.PreparingAtUtc.Value.UtcDateTime : null,
            order.ReadyAtUtc.HasValue ? order.ReadyAtUtc.Value.UtcDateTime : null,
            order.CollectedAtUtc.HasValue ? order.CollectedAtUtc.Value.UtcDateTime : null)
        {
            BiddingItems = order.BiddingItems.OrderBy(item => item.BiddingRequestItemId)
                .Select(item => new BiddingOrderItemResponse(item.BiddingAwardItemId, item.BiddingOfferId,
                    item.BiddingRequestItemId, item.Quantity, item.UnitPrice, item.LineTotal)).ToList()
        });
        return ReadPageAsync(orders, summaries, query, cancellationToken);
    }

    private static IQueryable<OrderEntity> Filter(IQueryable<OrderEntity> orders, BuyerOrderHistoryQuery query)
    {
        if (query.OrderId is { } orderId)
        {
            orders = orders.Where(order => order.Id == orderId);
        }

        if (query.OrderPaymentState is { } orderPaymentState)
        {
            orders = orders.Where(order => order.PaymentState == orderPaymentState);
        }

        if (query.PaymentMethod is { } paymentMethod)
        {
            orders = orders.Where(order => order.PaymentMethod == paymentMethod);
        }

        if (query.PaymentStatus is { } paymentStatus)
        {
            orders = orders.Where(order => order.Payment != null && order.Payment.Status == paymentStatus);
        }

        return orders;
    }

    private static async Task<(IReadOnlyList<T> Items, int TotalCount)> ReadPageAsync<T>(
        IQueryable<OrderEntity> orders, IQueryable<T> summaries, BuyerOrderHistoryQuery query, CancellationToken cancellationToken)
    {
        var totalCount = await orders.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        if (offset >= totalCount)
        {
            return (Array.Empty<T>(), totalCount);
        }

        var items = await summaries.Skip((int)offset).Take(query.PageSize).ToListAsync(cancellationToken);
        return (items, totalCount);
    }

    public Task<PickupOrderDetails?> FindOwnedPickupAsync(
        Guid orderId, Guid buyerUserId, CancellationToken cancellationToken) =>
        (from order in dbContext.Orders.AsNoTracking()
         join supplier in dbContext.Suppliers.AsNoTracking() on order.SupplierId equals supplier.Id
         where order.Id == orderId && order.BuyerUserId == buyerUserId
         select new PickupOrderDetails(
             order.Id, supplier.BusinessName, order.Total, order.Currency, order.PaymentMethod, order.PaymentState,
             order.Payment == null ? null : new OrderPaymentDetailsResponse(
                 order.Payment.Method, order.Payment.Status, order.Payment.AmountDue, order.Payment.ConfirmedAtUtc),
             order.IsPickupEnrolled, order.PickupCollectionAddress, order.PickupCollectionDistrict,
             order.PickupCollectionInstructions, order.ReadyAtUtc, order.CollectedAtUtc))
        .SingleOrDefaultAsync(cancellationToken);

    public async Task<OrderDetailsResponse?> FindSupplierOwnedAsync(
        Guid orderId, int supplierId, CancellationToken cancellationToken)
    {
        var details = await Details(dbContext.Orders.AsNoTracking()
            .Where(order => order.Id == orderId && order.SupplierId == supplierId)).SingleOrDefaultAsync(cancellationToken);
        if (details is null) return null;
        var biddingItems = await dbContext.Set<Ecommerce_Backend.Domain.Entities.Order.BiddingOrderItem>().AsNoTracking()
            .Where(item => item.OrderId == orderId).OrderBy(item => item.BiddingRequestItemId)
            .Select(item => new BiddingOrderItemResponse(item.BiddingAwardItemId, item.BiddingOfferId,
                item.BiddingRequestItemId, item.Quantity, item.UnitPrice, item.LineTotal))
            .ToListAsync(cancellationToken);
        return details with { BiddingItems = biddingItems };
    }

    internal IQueryable<OrderDetailsResponse> OwnedDetails(Guid orderId, Guid buyerUserId) =>
        Details(dbContext.Orders.AsNoTracking().Where(order => order.Id == orderId && order.BuyerUserId == buyerUserId));

    private IQueryable<OrderDetailsResponse> Details(IQueryable<OrderEntity> orders) =>
        (from order in orders
         join supplier in dbContext.Suppliers.AsNoTracking() on order.SupplierId equals supplier.Id
         select new OrderDetailsResponse(
             order.Id,
             supplier.Id,
             supplier.BusinessName,
             order.PaymentState,
             order.Total,
             order.Currency,
             order.Payment == null ? null : new OrderPaymentDetailsResponse(
                 order.Payment.Method, order.Payment.Status, order.Payment.AmountDue, order.Payment.ConfirmedAtUtc),
             order.Items.OrderBy(item => item.ProductId).Select(item => new OrderItemResponse(
                 item.ProductId, item.ProductName, item.Quantity, item.UnitPrice, item.LineTotal)).ToList(),
             order.CreatedAtUtc.HasValue ? order.CreatedAtUtc.Value.UtcDateTime : null,
             OrderEntity.GetFulfillmentProgress(order.IsPickupEnrolled, order.PreparingAtUtc, order.ReadyAtUtc, order.CollectedAtUtc).ToString(),
             order.PreparingAtUtc.HasValue ? order.PreparingAtUtc.Value.UtcDateTime : null,
             order.ReadyAtUtc.HasValue ? order.ReadyAtUtc.Value.UtcDateTime : null,
             order.CollectedAtUtc.HasValue ? order.CollectedAtUtc.Value.UtcDateTime : null))
        .AsSingleQuery();
}
