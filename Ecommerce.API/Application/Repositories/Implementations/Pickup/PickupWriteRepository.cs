using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Order;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Application.Repositories.Interfaces.Pickup;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Pickup;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Pickup;

public sealed class PickupWriteRepository(ApplicationDbContext dbContext) : IPickupWriteRepository, IOrderProgressRepository
{
    public Task<PickupWriteResult> ExecuteForOwnedOrderAsync(
        Guid orderId, AuthenticatedJwtAccount account, Func<OrderEntity, PickupWriteResult> update,
        CancellationToken cancellationToken) =>
        ExecuteAsync(orderId, account, null,
            order =>
            {
                var result = update(order);
                return (result, result.Outcome == PickupWriteOutcome.Applied);
            },
            new PickupWriteResult(PickupWriteOutcome.Forbidden),
            new PickupWriteResult(PickupWriteOutcome.NotFound), cancellationToken);

    public Task<OrderProgressResult> StartPreparingAsync(
        Guid orderId, AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken) =>
        ExecuteAsync(orderId, account, sessionId,
            order =>
            {
                var transition = order.StartPreparing(DateTimeOffset.UtcNow);
                var result = transition switch
                {
                    PreparationTransition.Applied or PreparationTransition.AlreadyApplied =>
                        new OrderProgressResult(OrderProgressOutcome.Success,
                            new(order.Id, nameof(FulfillmentProgress.Preparing), order.PreparingAtUtc!.Value.UtcDateTime)),
                    PreparationTransition.PickupHistoryUnknown => new(OrderProgressOutcome.PickupHistoryUnknown),
                    PreparationTransition.PaymentRecordInconsistent => new(OrderProgressOutcome.PaymentRecordInconsistent),
                    PreparationTransition.InvalidFulfillmentTransition => new(OrderProgressOutcome.InvalidFulfillmentTransition),
                    _ => throw new InvalidOperationException("Unexpected preparation transition.")
                };
                return (result, transition == PreparationTransition.Applied);
            },
            new OrderProgressResult(OrderProgressOutcome.Ineligible),
            new OrderProgressResult(OrderProgressOutcome.NotFound), cancellationToken);

    private async Task<TResult> ExecuteAsync<TResult>(
        Guid orderId, AuthenticatedJwtAccount account, Guid? sessionId,
        Func<OrderEntity, (TResult Result, bool Applied)> update,
        TResult ineligible, TResult notFound, CancellationToken cancellationToken)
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
            return ineligible;
        }

        var roles = await (from membership in dbContext.UserRoles
                           join role in dbContext.Roles on membership.RoleId equals role.Id
                           where membership.UserId == account.UserId
                           select role.Name).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
        {
            return ineligible;
        }

        var supplier = await dbContext.Suppliers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Suppliers] WITH (HOLDLOCK) WHERE [ApplicationUserId] = {account.UserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (supplier is null || supplier.ApprovalStatus != SupplierApprovalStatus.Approved)
        {
            return ineligible;
        }

        if (sessionId is { } id)
        {
            var session = await dbContext.AuthSessions.AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == id && row.UserId == account.UserId, cancellationToken);
            var now = DateTime.UtcNow;
            if (session is null || session.Role != UserRoles.Supplier || session.RevokedAtUtc.HasValue ||
                session.IdleExpiresAtUtc <= now || session.AbsoluteExpiresAtUtc <= now)
            {
                return ineligible;
            }
        }

        if (order is null || order.SupplierId != supplier.Id)
        {
            return notFound;
        }

        var (result, applied) = update(order);
        if (applied)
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
