using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Review;

public interface IReviewUpdateRepository
{
    Task<ReviewUpdatePersistenceResult> UpdateAsync(long reviewId, int rating, string? comment,
        AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken, long? expectedVersionTicks = null);
}

public enum ReviewUpdateOutcome
{
    Success,
    Unauthorized,
    Forbidden,
    NotFound,
    ConcurrentUpdate
    ,VersionConflict
}

public sealed record ReviewUpdatePersistenceResult(ReviewUpdateOutcome Outcome, ReviewEntity? Review = null);
