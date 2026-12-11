using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;

namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public interface IAssistantConversationService
{
    Task<AssistantConversationCreationResult> CreateAsync(
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        CancellationToken cancellationToken);

    Task<AssistantConversationHistoryResult> GetHistoryAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        AssistantConversationHistoryQuery query,
        CancellationToken cancellationToken);

    Task<AssistantConversationListResult> ListOwnedAsync(
        Guid buyerUserId, long tokenVersion, Guid sessionId,
        AssistantConversationListQuery query, CancellationToken cancellationToken);
}

public sealed record AssistantConversationCreationResult(
    AssistantConversationServiceOutcome Outcome,
    AssistantConversationCreatedResponse? Conversation = null);

public enum AssistantConversationServiceOutcome
{
    Created,
    Unauthorized,
    Forbidden
}

public sealed record AssistantConversationHistoryResult(
    AssistantConversationHistoryReadOutcome Outcome,
    AssistantConversationHistoryResponse? History = null);

public sealed record AssistantConversationListResult(
    AssistantConversationHistoryReadOutcome Outcome,
    AssistantConversationListResponse? Conversations = null);
