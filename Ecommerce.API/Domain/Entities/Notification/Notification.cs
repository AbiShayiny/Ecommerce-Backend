namespace Ecommerce_Backend.Domain.Entities.Notification;

public sealed class Notification
{
    public long Id { get; private set; }
    public Guid RecipientUserId { get; private set; }
    public NotificationType NotificationType { get; private set; }
    public string Title { get; private set; } = null!;
    public string Message { get; private set; } = null!;
    public bool IsRead { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ReadAtUtc { get; private set; }
    public RelatedEntityType? RelatedEntityType { get; private set; }
    public string? RelatedEntityId { get; private set; }
    public string EventKey { get; private set; } = null!;
}
