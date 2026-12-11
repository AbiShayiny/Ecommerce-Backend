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
    public long LastMessageSequence { get; private set; }
    public Guid? ProcessingLeaseId { get; private set; }
    public DateTime? ProcessingLeaseExpiresAtUtc { get; private set; }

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

    public bool TryAcquireProcessingLease(Guid leaseId, DateTime nowUtc, DateTime expiresAtUtc)
    {
        if (leaseId == Guid.Empty || nowUtc.Kind != DateTimeKind.Utc ||
            expiresAtUtc.Kind != DateTimeKind.Utc || expiresAtUtc <= nowUtc ||
            (ProcessingLeaseId.HasValue && ProcessingLeaseExpiresAtUtc > nowUtc))
        {
            return false;
        }

        ProcessingLeaseId = leaseId;
        ProcessingLeaseExpiresAtUtc = expiresAtUtc;
        return true;
    }

    public bool HasActiveProcessingLease(Guid leaseId, DateTime nowUtc) =>
        leaseId != Guid.Empty && nowUtc.Kind == DateTimeKind.Utc &&
        ProcessingLeaseId == leaseId && ProcessingLeaseExpiresAtUtc > nowUtc;

    public bool TryReleaseProcessingLease(Guid leaseId)
    {
        if (leaseId == Guid.Empty || ProcessingLeaseId != leaseId)
        {
            return false;
        }

        ProcessingLeaseId = null;
        ProcessingLeaseExpiresAtUtc = null;
        return true;
    }

    public bool TryCompleteMessagePair(
        Guid leaseId, long expectedSequence, long finalSequence, DateTime nowUtc)
    {
        if (!HasActiveProcessingLease(leaseId, nowUtc) || LastMessageSequence != expectedSequence ||
            expectedSequence < 0 || expectedSequence > long.MaxValue - 2 ||
            finalSequence != expectedSequence + 2)
        {
            return false;
        }

        LastMessageSequence = finalSequence;
        ProcessingLeaseId = null;
        ProcessingLeaseExpiresAtUtc = null;
        return true;
    }
}
