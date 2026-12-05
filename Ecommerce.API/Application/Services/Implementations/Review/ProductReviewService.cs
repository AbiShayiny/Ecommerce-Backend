using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Review;

namespace Ecommerce_Backend.Application.Services.Implementations.Review;

public sealed class ProductReviewService(
    IProductReviewRepository reviews, ICategoryService categories) : IProductReviewService
{
    public async Task<ProductReviewsResponse?> GetPublicReviewsAsync(
        int productId, ProductReviewsQuery query, CancellationToken cancellationToken)
    {
        var eligibleCategories = await categories.ListPublicAsync(cancellationToken);
        return await reviews.GetPublicReviewsAsync(
            productId, query, eligibleCategories.Select(category => category.Id).ToArray(), cancellationToken);
    }
}
