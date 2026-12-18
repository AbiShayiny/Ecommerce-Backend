using Ecommerce_Backend.Application.DTOs.Chatbot;

namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public interface IAssistantConversationService
{
    AssistantConversationCreated Create(Guid userId);

    AssistantHistoryResponse? GetHistory(
        Guid userId, Guid conversationId, int pageSize, long? beforeSequence);

    Task<AssistantSendResult> SendAsync(
        Guid userId, Guid conversationId, AssistantMessageRequest request,
        CancellationToken cancellationToken);
}

public enum AssistantSendStatus
{
    Succeeded,
    InvalidRequest,
    NotFound,
    MissingConfiguration,
    RateLimited,
    Unavailable,
    EmptyResponse,
    Cancelled
}

public sealed record AssistantSendResult(
    AssistantSendStatus Status,
    AssistantSendResponse? Response = null);
