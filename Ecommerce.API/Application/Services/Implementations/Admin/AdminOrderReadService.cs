using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminOrderReadService(ApplicationDbContext dbContext) : IAdminOrderReadService
{
    public async Task<AdminOrderListResponse> ListAsync(
        AdminOrderListQuery query, CancellationToken cancellationToken)
    {
        var orders = Filter(dbContext.Orders.AsNoTracking(), query);
        var totalCount = await orders.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;

        if (offset >= totalCount)
        {
            return new AdminOrderListResponse([], query.Page, query.PageSize, totalCount);
        }

        var items = await SelectPage(orders, (int)offset, query.PageSize).ToListAsync(cancellationToken);
        return new AdminOrderListResponse(items, query.Page, query.PageSize, totalCount);
    }

    internal static IQueryable<Order> Filter(IQueryable<Order> orders, AdminOrderListQuery query)
    {
        if (query.OrderId is { } orderId)
        {
            orders = orders.Where(order => order.Id == orderId);
        }

        if (query.BuyerUserId is { } buyerUserId)
        {
            orders = orders.Where(order => order.BuyerUserId == buyerUserId);
        }

        if (query.SupplierId is { } supplierId)
        {
            orders = orders.Where(order => order.SupplierId == supplierId);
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

    internal static IQueryable<AdminOrderSummary> SelectPage(IQueryable<Order> orders, int offset, int pageSize) =>
        orders.OrderBy(order => order.Id)
            .Skip(offset)
            .Take(pageSize)
            .Select(order => new AdminOrderSummary(
                order.Id,
                order.BuyerUserId,
                order.SupplierId,
                order.Total,
                order.Currency,
                order.PaymentState,
                order.PaymentMethod,
                order.Payment == null ? null : order.Payment.Status));
}
