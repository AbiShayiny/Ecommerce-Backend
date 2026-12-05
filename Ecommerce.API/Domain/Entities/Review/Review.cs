namespace Ecommerce_Backend.Domain.Entities.Review;

public sealed class Review
{
    public const int MinimumRating = 1;
    public const int MaximumRating = 5;
    public const int MaximumCommentLength = 1000;

    public long Id { get; private set; }
    public Guid OrderId { get; private set; }
    public int ProductId { get; private set; }
    public int Rating { get; private set; }
    public string? Comment { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
}
