using Ecommerce_Backend.Application.DTOs.Chatbot;

namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public enum AssistantMessageSubmissionStatus
{
    Created,
    InvalidRequest,
    Unauthorized,
    Forbidden,
    NotFound,
    Busy,
    ProviderBusy,
    Conflict,
    ProviderUnavailable,
    ProviderTimeout,
    InvalidProviderResponse,
    DatabaseUnavailable,
    PersistenceOutcomeUnknown
}

public sealed record AssistantMessageSubmissionResult(
    AssistantMessageSubmissionStatus Status,
    AssistantMessageSubmissionResponse? Response = null);

public interface IAssistantMessageService
{
    const int MaximumBuyerMessageLength = 2000;

    Task<AssistantMessageSubmissionResult> SubmitAsync(
        Guid conversationId,
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        string normalizedBuyerMessage,
        CancellationToken cancellationToken);
}
