using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Application.Services.Implementations.Review;

public sealed class ReviewCreationService(IReviewCreationRepository repository, TimeProvider clock)
    : IReviewCreationService
{
    public async Task<ReviewCreationResult> CreateAsync(Guid orderId, CreateReviewRequest request,
        AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var review = ReviewEntity.Create(orderId, request.ProductId, request.Rating, request.Comment, clock.GetUtcNow());
        var outcome = await repository.CreateAsync(review, account, sessionId, cancellationToken);
        return outcome == ReviewCreationOutcome.Created
            ? new(outcome, new(review.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), review.Rating, review.Comment, review.CreatedAtUtc, "Anonymous"))
            : new(outcome);
    }
}
