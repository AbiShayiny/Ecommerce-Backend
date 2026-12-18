namespace Ecommerce_Backend.Application.DTOs.Review;

public sealed class PublicReviewsPageResponse
{
    public IReadOnlyList<PublicReviewResponse> Items { get; init; } = Array.Empty<PublicReviewResponse>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalReviewCount { get; init; }
    public int TotalPages { get; init; }
    public decimal? AverageRating { get; init; }
}

public sealed class PublicReviewResponse
{
    public int Id { get; init; }
    public int Rating { get; init; }
    public string? Comment { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public string ReviewerDisplayName { get; init; } = "Anonymous";
}
