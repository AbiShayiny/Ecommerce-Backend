using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Review;

public sealed class ReviewUpdateRepository(ApplicationDbContext db, TimeProvider clock) : IReviewUpdateRepository
{
    public async Task<ReviewUpdatePersistenceResult> UpdateAsync(long reviewId, int rating, string? comment,
        AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken)
    {
        try
        {
            // Locate the candidate before taking locks, then verify the association under the write transaction.
            var orderId = await (from review in db.Reviews
                                 join purchase in db.Orders on review.OrderId equals purchase.Id
                                 where review.Id == reviewId && purchase.BuyerUserId == account.UserId
                                 select (Guid?)purchase.Id).SingleOrDefaultAsync(cancellationToken);

            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            // Use the same Order-first lock order as review creation, payment, and pickup.
            var order = orderId.HasValue
                ? await db.Orders.FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[Orders] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [Id] = {orderId.Value} AND [BuyerUserId] = {account.UserId}
                    """).AsNoTracking().SingleOrDefaultAsync(cancellationToken)
                : null;

            var reviewToUpdate = order is null ? null : await db.Reviews.FromSqlInterpolated($"""
                SELECT * FROM [dbo].[Reviews] WITH (UPDLOCK, HOLDLOCK)
                WHERE [Id] = {reviewId} AND [OrderId] = {order.Id}
                """).AsTracking().SingleOrDefaultAsync(cancellationToken);

            var access = await ReviewBuyerAccess.CheckAsync(db, account, sessionId, clock, cancellationToken);
            if (access == ReviewBuyerAccess.Outcome.Unauthorized)
            {
                return new(ReviewUpdateOutcome.Unauthorized);
            }
            if (access == ReviewBuyerAccess.Outcome.Forbidden)
            {
                return new(ReviewUpdateOutcome.Forbidden);
            }
            if (reviewToUpdate is null)
            {
                return new(ReviewUpdateOutcome.NotFound);
            }

            if (reviewToUpdate.Update(rating, comment, clock.GetUtcNow()))
            {
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return new(ReviewUpdateOutcome.Success, reviewToUpdate);
        }
        catch (Exception exception) when (IsConcurrencyConflict(exception) && !cancellationToken.IsCancellationRequested)
        {
            return new(ReviewUpdateOutcome.ConcurrentUpdate);
        }
    }

    internal static bool IsConcurrencyConflict(Exception exception) =>
        exception is DbUpdateConcurrencyException ||
        (exception is DbUpdateException ? exception.InnerException : exception) is SqlException { Number: 1205 };
}
