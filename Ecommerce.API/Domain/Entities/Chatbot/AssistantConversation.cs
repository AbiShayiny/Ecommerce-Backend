namespace Ecommerce_Backend.Domain.Entities.Chatbot;

public sealed class AssistantConversation
{
    private AssistantConversation()
    {
    }

    private AssistantConversation(Guid id, int buyerId, DateTime createdAtUtc)
    {
        Id = id;
        BuyerId = buyerId;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public int BuyerId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static AssistantConversation Create(Guid id, int buyerId, DateTime createdAtUtc)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A server-generated conversation identifier is required.", nameof(id));
        }

        if (buyerId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(buyerId));
        }

        if (createdAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Conversation creation time must be UTC.", nameof(createdAtUtc));
        }

        return new AssistantConversation(id, buyerId, createdAtUtc);
    }
}
