using Ecommerce_Backend.Application.DTOs.Review;

namespace Ecommerce_Backend.Application.Services.Interfaces.Review;

public interface IProductReviewService
{
    Task<ProductReviewsResponse?> GetPublicReviewsAsync(
        int productId, ProductReviewsQuery query, CancellationToken cancellationToken);
}
