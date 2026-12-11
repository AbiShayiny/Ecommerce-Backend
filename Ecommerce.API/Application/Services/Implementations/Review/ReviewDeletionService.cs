using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;

namespace Ecommerce_Backend.Application.Services.Implementations.Review;

public sealed class ReviewDeletionService(IReviewDeletionRepository repository) : IReviewDeletionService
{
    public Task<ReviewDeletionOutcome> DeleteAsync(long reviewId, AuthenticatedJwtAccount account, Guid sessionId,
        CancellationToken cancellationToken, long? expectedVersionTicks = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reviewId);
        return repository.DeleteAsync(reviewId, account, sessionId, cancellationToken, expectedVersionTicks);
    }
}
