using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Review;

public sealed class ReviewDeletionRepository(ApplicationDbContext db, TimeProvider clock) : IReviewDeletionRepository
{
    public async Task<ReviewDeletionOutcome> DeleteAsync(long reviewId, AuthenticatedJwtAccount account,
        Guid sessionId, CancellationToken cancellationToken, long? expectedVersionTicks = null)
    {
        try
        {
            var orderId = await OwnedReviewQueries.FindOrderIdAsync(db, reviewId, account.UserId, cancellationToken);
            await using var transaction = db.Database.CurrentTransaction is null
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken) : null;

            var reviewToDelete = orderId is { } purchaseId
                ? await (await OwnedReviewQueries.LockAsync(db, reviewId, purchaseId, account.UserId, cancellationToken))
                    .AsNoTracking().SingleOrDefaultAsync(cancellationToken)
                : null;

            var access = await ReviewBuyerAccess.CheckAsync(db, account, sessionId, clock, cancellationToken);
            if (access == ReviewBuyerAccess.Outcome.Unauthorized)
            {
                return ReviewDeletionOutcome.Unauthorized;
            }
            if (access == ReviewBuyerAccess.Outcome.Forbidden)
            {
                return ReviewDeletionOutcome.Forbidden;
            }
            if (reviewToDelete is null)
            {
                return ReviewDeletionOutcome.NotFound;
            }

            if (expectedVersionTicks is { } expected && (reviewToDelete.ModifiedAtUtc ?? reviewToDelete.CreatedAtUtc).UtcTicks != expected)
                return ReviewDeletionOutcome.VersionConflict;

            var affected = await db.Reviews.Where(review => review.Id == reviewToDelete.Id &&
                    review.OrderId == reviewToDelete.OrderId && review.ProductId == reviewToDelete.ProductId)
                .ExecuteDeleteAsync(cancellationToken);
            if (affected != 1)
            {
                return ReviewDeletionOutcome.ConcurrentDelete;
            }

            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return ReviewDeletionOutcome.Deleted;
        }
        catch (Exception exception) when (OwnedReviewQueries.IsConcurrencyConflict(exception) &&
            !cancellationToken.IsCancellationRequested)
        {
            return ReviewDeletionOutcome.ConcurrentDelete;
        }
    }
}
