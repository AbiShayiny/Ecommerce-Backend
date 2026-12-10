namespace Ecommerce_Backend.Application.DTOs.Review;

public sealed record ProductReviewResponse(
    string Id, int Rating, string? Comment, DateTimeOffset CreatedAtUtc, string ReviewerDisplayName);

public sealed record ProductReviewsResponse(
    IReadOnlyList<ProductReviewResponse> Items,
    int Page,
    int PageSize,
    int TotalReviewCount,
    int TotalPages,
    double? AverageRating);
