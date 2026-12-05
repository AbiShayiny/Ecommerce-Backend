using Ecommerce_Backend.Application.DTOs.Review;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Review;

public interface IProductReviewRepository
{
    Task<ProductReviewsResponse?> GetPublicReviewsAsync(
        int productId, ProductReviewsQuery query, int[] eligibleCategoryIds, CancellationToken cancellationToken);
}
