using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Review;

public interface IReviewDeletionRepository
{
    Task<ReviewDeletionOutcome> DeleteAsync(long reviewId, AuthenticatedJwtAccount account, Guid sessionId,
        CancellationToken cancellationToken, long? expectedVersionTicks = null);
}

public enum ReviewDeletionOutcome
{
    Deleted,
    Unauthorized,
    Forbidden,
    NotFound,
    ConcurrentDelete,
    VersionConflict
}
