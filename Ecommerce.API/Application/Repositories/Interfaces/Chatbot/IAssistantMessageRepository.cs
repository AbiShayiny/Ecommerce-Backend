using Ecommerce_Backend.Domain.Entities.Chatbot;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;

public enum AssistantMessagePreparationStatus
{
    Prepared,
    Unauthorized,
    Forbidden,
    NotFound,
    Busy
}

public sealed record AssistantStoredMessage(
    long SequenceNumber,
    AssistantMessageRole Role,
    string Content);

public sealed record AssistantMessagePreparationResult(
    AssistantMessagePreparationStatus Status,
    int BuyerId = 0,
    long LastMessageSequence = 0,
    IReadOnlyList<AssistantStoredMessage>? History = null);

public enum AssistantMessageCommitStatus
{
    Persisted,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict
}

public interface IAssistantMessageRepository
{
    Task<AssistantMessagePreparationResult> AcquireProcessingLeaseAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        Guid leaseId,
        CancellationToken cancellationToken);

    Task<AssistantMessageCommitStatus> PersistPairAsync(
        Guid conversationId,
        int buyerId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        Guid leaseId,
        long expectedLastSequence,
        AssistantMessage buyerMessage,
        AssistantMessage assistantMessage,
        CancellationToken cancellationToken);

    Task ReleaseProcessingLeaseAsync(
        Guid conversationId,
        Guid leaseId,
        CancellationToken cancellationToken);
}

public sealed class AssistantMessagePersistenceOutcomeUnknownException : Exception
{
    public AssistantMessagePersistenceOutcomeUnknownException()
        : base("The Assistant message persistence result could not be confirmed.")
    {
    }
}
