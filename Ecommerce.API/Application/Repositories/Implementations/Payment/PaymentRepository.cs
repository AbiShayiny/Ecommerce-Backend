using Ecommerce_Backend.Application.Repositories.Interfaces.Payment;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Payment;

public sealed class PaymentRepository(ApplicationDbContext dbContext) : IPaymentRepository
{
    public async Task<TResult> ExecuteForOrderAsync<TResult>(
        Guid orderId, Guid? supplierUserId, Func<OrderEntity?, SupplierEntity?, TResult> update,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var order = await dbContext.Orders.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Orders] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {orderId}
            """).Include(order => order.Payment).SingleOrDefaultAsync(cancellationToken);

        var supplier = supplierUserId is { } userId
            ? await dbContext.Suppliers.FromSqlInterpolated($"""
                SELECT * FROM [dbo].[Suppliers] WITH (HOLDLOCK) WHERE [ApplicationUserId] = {userId}
                """).AsNoTracking().SingleOrDefaultAsync(cancellationToken)
            : null;

        var result = update(order, supplier);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
