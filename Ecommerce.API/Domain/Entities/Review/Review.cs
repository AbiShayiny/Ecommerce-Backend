using Ecommerce_Backend.Domain.Enums.Review;

namespace Ecommerce_Backend.Domain.Entities.Review;

public sealed class Review
{
    private Review() { }

    public Review(Guid buyerUserId, Guid orderId, int productId, int rating, string? comment, DateTime createdAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(buyerUserId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(orderId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        ValidateRating(rating);
        ValidateComment(comment);
        if (createdAtUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Review time must be UTC.", nameof(createdAtUtc));

        BuyerUserId = buyerUserId;
        OrderId = orderId;
        ProductId = productId;
        Rating = rating;
        Comment = NormalizeComment(comment);
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = createdAtUtc;
        ModerationStatus = ReviewModerationStatus.Approved;
    }

    public int Id { get; private set; }
    public Guid BuyerUserId { get; private set; }
    public Guid OrderId { get; private set; }
    public int ProductId { get; private set; }
    public int Rating { get; private set; }
    public string? Comment { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public ReviewModerationStatus ModerationStatus { get; private set; }
    public string? ModerationReason { get; private set; }
    public Guid? ModeratedByAdminUserId { get; private set; }
    public DateTime? ModeratedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    public bool UpdateByBuyer(int rating, string? comment, DateTime updatedAtUtc)
    {
        ValidateRating(rating);
        ValidateComment(comment);
        if (updatedAtUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Review time must be UTC.", nameof(updatedAtUtc));

        var normalized = NormalizeComment(comment);
        var changed = Rating != rating || Comment != normalized || ModerationStatus != ReviewModerationStatus.Approved ||
            ModerationReason is not null || ModeratedByAdminUserId is not null || ModeratedAtUtc is not null;
        Rating = rating;
        Comment = normalized;
        ModerationStatus = ReviewModerationStatus.Approved;
        ModerationReason = null;
        ModeratedByAdminUserId = null;
        ModeratedAtUtc = null;
        if (changed) UpdatedAtUtc = updatedAtUtc;
        return changed;
    }

    public void Moderate(ReviewModerationStatus status, string? reason, Guid adminUserId, DateTime moderatedAtUtc)
    {
        if (status is not (ReviewModerationStatus.Approved or ReviewModerationStatus.Hidden or ReviewModerationStatus.Rejected))
            throw new ArgumentOutOfRangeException(nameof(status));
        ArgumentOutOfRangeException.ThrowIfEqual(adminUserId, Guid.Empty);
        if (moderatedAtUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Moderation time must be UTC.", nameof(moderatedAtUtc));
        ValidateComment(reason);

        ModerationStatus = status;
        ModerationReason = NormalizeComment(reason);
        ModeratedByAdminUserId = adminUserId;
        ModeratedAtUtc = moderatedAtUtc;
    }

    private static void ValidateRating(int rating)
    {
        if (rating is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(rating));
    }

    private static void ValidateComment(string? comment)
    {
        if (comment is not null && comment.Length > 1000)
            throw new ArgumentException("Review text must be at most 1000 characters.", nameof(comment));
    }

    private static string? NormalizeComment(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
