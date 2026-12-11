namespace Ecommerce_Backend.Application.DTOs.Review;

public sealed class ProductReviewsQuery
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}
