using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

public sealed class AssistantConversationService(
    IAssistantConversationRepository repository,
    TimeProvider clock) : IAssistantConversationService
{
    public async Task<AssistantConversationCreationResult> CreateAsync(
        Guid buyerUserId,
        long tokenVersion,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (buyerUserId == Guid.Empty || sessionId == Guid.Empty)
        {
            return new(AssistantConversationServiceOutcome.Unauthorized);
        }

        var conversationId = Guid.NewGuid();
        var createdAtUtc = clock.GetUtcNow().UtcDateTime;
        var outcome = await repository.CreateAsync(
            conversationId,
            buyerUserId,
            tokenVersion,
            sessionId,
            createdAtUtc,
            cancellationToken);

        return outcome switch
        {
            AssistantConversationCreationOutcome.Created => new(
                AssistantConversationServiceOutcome.Created,
                new AssistantConversationCreatedResponse(conversationId, createdAtUtc)),
            AssistantConversationCreationOutcome.Unauthorized => new(AssistantConversationServiceOutcome.Unauthorized),
            AssistantConversationCreationOutcome.Forbidden => new(AssistantConversationServiceOutcome.Forbidden),
            _ => throw new InvalidOperationException("Unexpected assistant conversation creation outcome.")
        };
    }
}
