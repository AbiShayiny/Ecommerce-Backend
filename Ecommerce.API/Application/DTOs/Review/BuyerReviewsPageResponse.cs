namespace Ecommerce_Backend.Application.DTOs.Review;

public sealed class BuyerReviewsPageResponse
{
    public IReadOnlyList<BuyerReviewResponse> Items { get; init; } = Array.Empty<BuyerReviewResponse>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

public sealed class BuyerReviewResponse : ReviewResponse
{
    public string ProductName { get; init; } = string.Empty;
}
