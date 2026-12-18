using Ecommerce_Backend.Domain.Enums.Review;

namespace Ecommerce_Backend.Application.DTOs.Review;

public sealed class AdminReviewListQuery
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public ReviewModerationStatus? Status { get; init; }
    public int? ProductId { get; init; }
    public string? Search { get; init; }
}

public sealed class AdminReviewsPageResponse
{
    public IReadOnlyList<AdminReviewResponse> Items { get; init; } = Array.Empty<AdminReviewResponse>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
}

public sealed class AdminReviewResponse : ReviewResponse
{
    public string ProductName { get; init; } = string.Empty;
    public Guid BuyerUserId { get; init; }
}

public sealed class AdminModerateReviewRequest
{
    public string? ModerationStatus { get; init; }
    public string? Reason { get; init; }
    public string? ETag { get; init; }
}

public sealed class ReviewModerationHistoryResponse
{
    public long Id { get; init; }
    public int ReviewId { get; init; }
    public Guid AdminUserId { get; init; }
    public ReviewModerationStatus PreviousStatus { get; init; }
    public ReviewModerationStatus NewStatus { get; init; }
    public string? Reason { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}
