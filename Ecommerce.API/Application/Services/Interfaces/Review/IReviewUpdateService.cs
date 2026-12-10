using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Review;

public interface IReviewUpdateService
{
    Task<ReviewUpdateResult> UpdateAsync(long reviewId, UpdateReviewRequest request,
        AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken, long? expectedVersionTicks = null);
}

public sealed record ReviewUpdateResult(ReviewUpdateOutcome Outcome, ProductReviewResponse? Review = null, long? VersionTicks = null);
