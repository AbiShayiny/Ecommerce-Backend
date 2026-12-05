using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using ReviewEntity = Ecommerce_Backend.Domain.Entities.Review.Review;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Review;

public interface IReviewCreationRepository
{
    Task<ReviewCreationOutcome> CreateAsync(
        ReviewEntity review, AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken);
}

public enum ReviewCreationOutcome
{
    Created,
    Unauthorized,
    Forbidden,
    NotFound,
    PurchaseNotEligible,
    ReviewAlreadyExists
}
