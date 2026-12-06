namespace Ecommerce_Backend.Domain.Entities.Chatbot;

public enum AssistantMessageRole
{
    Buyer,
    Assistant
}

public sealed class AssistantMessage
{
    public const int MaximumContentLength = 4000;

    private AssistantMessage()
    {
    }

    private AssistantMessage(
        Guid id, Guid conversationId, long sequenceNumber, AssistantMessageRole role,
        string content, DateTime createdAtUtc)
    {
        Id = id;
        ConversationId = conversationId;
        SequenceNumber = sequenceNumber;
        Role = role;
        Content = content;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public long SequenceNumber { get; private set; }
    public AssistantMessageRole Role { get; private set; }
    public string Content { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; }

    public static AssistantMessage Create(
        Guid id,
        Guid conversationId,
        long sequenceNumber,
        AssistantMessageRole role,
        string content,
        DateTime createdAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var normalizedContent = content.Trim();
        if (id == Guid.Empty || conversationId == Guid.Empty || sequenceNumber <= 0 ||
            role is not (AssistantMessageRole.Buyer or AssistantMessageRole.Assistant) ||
            normalizedContent.Length > MaximumContentLength || createdAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Assistant message data is invalid.");
        }

        return new AssistantMessage(id, conversationId, sequenceNumber, role, normalizedContent, createdAtUtc);
    }
}
