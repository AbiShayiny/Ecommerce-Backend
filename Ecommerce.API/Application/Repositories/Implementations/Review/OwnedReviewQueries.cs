using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Review;

internal static class OwnedReviewQueries
{
    internal static Task<Guid?> FindOrderIdAsync(ApplicationDbContext db, long reviewId, Guid buyerUserId,
        CancellationToken cancellationToken) =>
        (from review in db.Reviews
         join order in db.Orders on review.OrderId equals order.Id
         where review.Id == reviewId && order.BuyerUserId == buyerUserId
         select (Guid?)order.Id).SingleOrDefaultAsync(cancellationToken);

    // The caller holds a serializable transaction through the write. Match the Order-first lock order
    // used by review creation, payment, and pickup, and recheck ownership after the initial lookup.
    internal static async Task<IQueryable<ReviewEntity>> LockAsync(ApplicationDbContext db, long reviewId,
        Guid orderId, Guid buyerUserId, CancellationToken cancellationToken)
    {
        var ownedOrder = await db.Orders.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Orders] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {orderId} AND [BuyerUserId] = {buyerUserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return ownedOrder is not null
            ? db.Reviews.FromSqlInterpolated($"""
                SELECT * FROM [dbo].[Reviews] WITH (UPDLOCK, HOLDLOCK)
                WHERE [Id] = {reviewId} AND [OrderId] = {orderId}
                """)
            : db.Reviews.Where(_ => false);
    }

    internal static bool IsConcurrencyConflict(Exception exception) =>
        exception is DbUpdateConcurrencyException ||
        (exception is DbUpdateException ? exception.InnerException : exception) is SqlException { Number: 1205 };
}
