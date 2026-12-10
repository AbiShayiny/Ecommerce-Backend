using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Domain.Entities.Chatbot;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;

public interface IAssistantConversationRepository
{
    Task<AssistantConversationCreationOutcome> CreateAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        DateTime createdAtUtc,
        CancellationToken cancellationToken);

    Task<AssistantConversationHistoryReadResult> GetHistoryAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        int pageSize,
        long? beforeSequence,
        CancellationToken cancellationToken);

    Task<AssistantConversationListReadResult> ListOwnedAsync(
        Guid buyerUserId, long tokenVersion, Guid sessionId, int page, int pageSize,
        CancellationToken cancellationToken);
}

public enum AssistantConversationCreationOutcome
{
    Created,
    Unauthorized,
    Forbidden
}

public sealed class AssistantConversationPersistenceOutcomeUnknownException : Exception
{
    public AssistantConversationPersistenceOutcomeUnknownException()
        : base("The conversation creation result could not be confirmed.")
    {
    }
}

public enum AssistantConversationHistoryReadOutcome
{
    Retrieved,
    InvalidRequest,
    Unauthorized,
    Forbidden,
    NotFound
}

public sealed record AssistantConversationHistoryMessage(
    Guid MessageId,
    long SequenceNumber,
    AssistantMessageRole Role,
    string Content,
    DateTime CreatedAtUtc);

public sealed record AssistantConversationHistorySnapshot(
    Guid ConversationId,
    DateTime CreatedAtUtc,
    IReadOnlyList<AssistantConversationHistoryMessage> Messages,
    bool HasMore,
    long? NextBeforeSequence);

public sealed record AssistantConversationHistoryReadResult(
    AssistantConversationHistoryReadOutcome Outcome,
    AssistantConversationHistorySnapshot? Snapshot = null);

public sealed record AssistantConversationListReadResult(
    AssistantConversationHistoryReadOutcome Outcome,
    IReadOnlyList<AssistantConversationListItem>? Items = null,
    int TotalCount = 0);
