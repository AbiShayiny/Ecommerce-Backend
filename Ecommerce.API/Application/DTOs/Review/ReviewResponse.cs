using Ecommerce_Backend.Domain.Enums.Review;

namespace Ecommerce_Backend.Application.DTOs.Review;

public class ReviewResponse
{
    public int Id { get; init; }
    public int ProductId { get; init; }
    public Guid OrderId { get; init; }
    public int Rating { get; init; }
    public string? Comment { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime UpdatedAtUtc { get; init; }
    public string ReviewerDisplayName { get; init; } = "Anonymous";
    public ReviewModerationStatus ModerationStatus { get; init; }
    public string? ModerationReason { get; init; }
    public DateTime? ModeratedAtUtc { get; init; }
    public string ETag { get; init; } = string.Empty;
}
