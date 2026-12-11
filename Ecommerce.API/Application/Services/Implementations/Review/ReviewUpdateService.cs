using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;

namespace Ecommerce_Backend.Application.Services.Implementations.Review;

public sealed class ReviewUpdateService(IReviewUpdateRepository repository) : IReviewUpdateService
{
    public async Task<ReviewUpdateResult> UpdateAsync(long reviewId, UpdateReviewRequest request,
        AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken, long? expectedVersionTicks = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reviewId);
        var result = await repository.UpdateAsync(reviewId, request.Rating, request.Comment,
            account, sessionId, cancellationToken, expectedVersionTicks);
        return new(result.Outcome, result.Review is { } review
            ? new(review.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), review.Rating, review.Comment, review.CreatedAtUtc, "Anonymous")
            : null, result.Review is { } versioned ? (versioned.ModifiedAtUtc ?? versioned.CreatedAtUtc).UtcTicks : null);
    }
}
