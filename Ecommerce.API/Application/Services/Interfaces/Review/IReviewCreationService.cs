using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Review;

public interface IReviewCreationService
{
    Task<ReviewCreationResult> CreateAsync(Guid orderId, CreateReviewRequest request,
        AuthenticatedJwtAccount account, Guid sessionId, CancellationToken cancellationToken);
}

public sealed record ReviewCreationResult(ReviewCreationOutcome Outcome, ProductReviewResponse? Review = null);
