using Ecommerce_Backend.Domain.Enums.Review;

namespace Ecommerce_Backend.Domain.Entities.Review;

public sealed class ReviewModerationAudit
{
    private ReviewModerationAudit() { }

    public ReviewModerationAudit(int reviewId, Guid adminUserId, ReviewModerationStatus previousStatus,
        ReviewModerationStatus newStatus, string? reason, DateTime createdAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reviewId);
        ArgumentOutOfRangeException.ThrowIfEqual(adminUserId, Guid.Empty);
        if (createdAtUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Audit time must be UTC.", nameof(createdAtUtc));
        ReviewId = reviewId;
        AdminUserId = adminUserId;
        PreviousStatus = previousStatus;
        NewStatus = newStatus;
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        CreatedAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }
    public int ReviewId { get; private set; }
    public Guid AdminUserId { get; private set; }
    public ReviewModerationStatus PreviousStatus { get; private set; }
    public ReviewModerationStatus NewStatus { get; private set; }
    public string? Reason { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
}
