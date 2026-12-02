using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Repositories.Interfaces.Order;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Order;

public sealed class OrderReadRepository(ApplicationDbContext dbContext) : IOrderReadRepository
{
    public Task<OrderDetailsResponse?> FindOwnedAsync(
        Guid orderId, Guid buyerUserId, CancellationToken cancellationToken) =>
        OwnedDetails(orderId, buyerUserId).SingleOrDefaultAsync(cancellationToken);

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

    internal IQueryable<OrderDetailsResponse> OwnedDetails(Guid orderId, Guid buyerUserId) =>
        (from order in dbContext.Orders.AsNoTracking()
         join supplier in dbContext.Suppliers.AsNoTracking() on order.SupplierId equals supplier.Id
         where order.Id == orderId && order.BuyerUserId == buyerUserId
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
                 item.ProductId, item.ProductName, item.Quantity, item.UnitPrice, item.LineTotal)).ToList()))
        .AsSingleQuery();
}
