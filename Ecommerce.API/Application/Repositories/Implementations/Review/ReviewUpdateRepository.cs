using System.Data;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Review;

public sealed class ReviewUpdateRepository(ApplicationDbContext db, TimeProvider clock) : IReviewUpdateRepository
{
    public async Task<ReviewUpdatePersistenceResult> UpdateAsync(long reviewId, int rating, string? comment,
        AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken, long? expectedVersionTicks = null)
    {
        try
        {
            var orderId = await OwnedReviewQueries.FindOrderIdAsync(db, reviewId, account.UserId, cancellationToken);

            await using var transaction = db.Database.CurrentTransaction is null
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken) : null;

            var reviewToUpdate = orderId is { } purchaseId
                ? await (await OwnedReviewQueries.LockAsync(db, reviewId, purchaseId, account.UserId, cancellationToken))
                    .AsTracking().SingleOrDefaultAsync(cancellationToken)
                : null;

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

            if (expectedVersionTicks is { } expected && (reviewToUpdate.ModifiedAtUtc ?? reviewToUpdate.CreatedAtUtc).UtcTicks != expected)
                return new(ReviewUpdateOutcome.VersionConflict);

            if (reviewToUpdate.Update(rating, comment, clock.GetUtcNow()))
            {
                await db.SaveChangesAsync(cancellationToken);
            }

            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return new(ReviewUpdateOutcome.Success, reviewToUpdate);
        }
        catch (Exception exception) when (OwnedReviewQueries.IsConcurrencyConflict(exception) &&
            !cancellationToken.IsCancellationRequested)
        {
            return new(ReviewUpdateOutcome.ConcurrentUpdate);
        }
    }

}
