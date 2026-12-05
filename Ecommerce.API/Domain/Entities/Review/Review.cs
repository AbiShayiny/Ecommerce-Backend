namespace Ecommerce_Backend.Domain.Entities.Review;

public sealed class Review
{
    public const int MinimumRating = 1;
    public const int MaximumRating = 5;
    public const int MaximumCommentLength = 1000;

    private Review() { }

    internal static Review Create(Guid orderId, int productId, int rating, string? comment, DateTimeOffset createdAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(orderId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        ArgumentOutOfRangeException.ThrowIfLessThan(rating, MinimumRating);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rating, MaximumRating);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(comment?.Length ?? 0, MaximumCommentLength);
        return new Review
        {
            OrderId = orderId,
            ProductId = productId,
            Rating = rating,
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
            CreatedAtUtc = createdAtUtc.ToUniversalTime()
        };
    }

    public long Id { get; private set; }
    public Guid OrderId { get; private set; }
    public int ProductId { get; private set; }
    public int Rating { get; private set; }
    public string? Comment { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
}
