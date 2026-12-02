using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Pickup;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Pickup;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Pickup;

public sealed class PickupWriteRepository(ApplicationDbContext dbContext) : IPickupWriteRepository
{
    public async Task<PickupWriteResult> ExecuteForOwnedOrderAsync(
        Guid orderId, AuthenticatedJwtAccount account, Func<OrderEntity, PickupWriteResult> update,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        // Take the same Order lock as Payment before reading either business state.
        var order = await LockOrder(orderId).SingleOrDefaultAsync(cancellationToken);

        // Hold the account and role reads through commit, before reading the Supplier profile.
        var user = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (HOLDLOCK) WHERE [Id] = {account.UserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != account.TokenVersion ||
            (user.LockoutEnabled && user.LockoutEnd >= DateTimeOffset.UtcNow))
        {
            return new(PickupWriteOutcome.Forbidden);
        }

        var roles = await (from membership in dbContext.UserRoles
                           join role in dbContext.Roles on membership.RoleId equals role.Id
                           where membership.UserId == account.UserId
                           select role.Name).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
        {
            return new(PickupWriteOutcome.Forbidden);
        }

        var supplier = await dbContext.Suppliers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Suppliers] WITH (HOLDLOCK) WHERE [ApplicationUserId] = {account.UserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (supplier is null || supplier.ApprovalStatus != SupplierApprovalStatus.Approved)
        {
            return new(PickupWriteOutcome.Forbidden);
        }

        if (order is null || order.SupplierId != supplier.Id)
        {
            return new(PickupWriteOutcome.NotFound);
        }

        var result = update(order);
        if (result.Outcome == PickupWriteOutcome.Applied)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    internal IQueryable<OrderEntity> LockOrder(Guid orderId) =>
        dbContext.Orders.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Orders] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {orderId}
            """).Include(order => order.Payment);
}
