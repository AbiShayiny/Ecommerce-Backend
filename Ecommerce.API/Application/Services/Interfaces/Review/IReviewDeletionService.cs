using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Review;

public interface IReviewDeletionService
{
    Task<ReviewDeletionOutcome> DeleteAsync(long reviewId, AuthenticatedJwtAccount account, Guid sessionId,
        CancellationToken cancellationToken, long? expectedVersionTicks = null);
}
