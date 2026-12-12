namespace Ecommerce_Backend.Domain.Entities.Notification;

public sealed class Notification
{
    internal static Notification Create(
        Guid recipientUserId, NotificationType notificationType, string title, string message,
        DateTimeOffset createdAtUtc, string eventKey, RelatedEntityType? relatedEntityType = null,
        string? relatedEntityId = null)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(recipientUserId, Guid.Empty);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventKey);
        if (title.Length > 160 || message.Length > 1000 || eventKey.Length > 128 ||
            (relatedEntityType is null) != (relatedEntityId is null))
        {
            throw new ArgumentException("Notification data is invalid.");
        }

        return new Notification
        {
            RecipientUserId = recipientUserId,
            NotificationType = notificationType,
            Title = title.Trim(),
            Message = message.Trim(),
            CreatedAtUtc = createdAtUtc.ToUniversalTime(),
            EventKey = eventKey,
            RelatedEntityType = relatedEntityType,
            RelatedEntityId = relatedEntityId
        };
    }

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
