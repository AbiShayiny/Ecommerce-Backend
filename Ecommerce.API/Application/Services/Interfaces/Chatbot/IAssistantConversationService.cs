using Ecommerce_Backend.Application.DTOs.Chatbot;

namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public interface IAssistantConversationService
{
    Task<AssistantConversationCreationResult> CreateAsync(
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        CancellationToken cancellationToken);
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
