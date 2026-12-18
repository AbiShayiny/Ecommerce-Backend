using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using FluentValidation;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

public sealed class AssistantConversationService(
    InMemoryAssistantConversationStore conversations,
    IGeminiClient gemini,
    IValidator<AssistantMessageRequest> validator) : IAssistantConversationService
{
    public AssistantConversationCreated Create(Guid userId)
    {
        var conversation = conversations.Create(userId);
        return new(conversation.Id, conversation.CreatedAtUtc);
    }

    public AssistantHistoryResponse? GetHistory(
        Guid userId, Guid conversationId, int pageSize, long? beforeSequence)
    {
        var conversation = conversations.FindOwned(userId, conversationId);
        if (conversation is null) return null;
        pageSize = Math.Clamp(pageSize, 1, 100);
        var all = conversation.Snapshot();
        var eligible = beforeSequence is { } before
            ? all.Where(message => message.SequenceNumber < before).ToArray()
            : all.ToArray();
        var page = eligible.TakeLast(pageSize).ToArray();
        var hasMore = page.Length < eligible.Length;
        return new(conversation.Id, conversation.CreatedAtUtc, page,
            new(pageSize, hasMore, hasMore ? page[0].SequenceNumber : null));
    }

    public async Task<AssistantSendResult> SendAsync(
        Guid userId, Guid conversationId, AssistantMessageRequest request,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid) return new(AssistantSendStatus.InvalidRequest);

        var conversation = conversations.FindOwned(userId, conversationId);
        if (conversation is null) return new(AssistantSendStatus.NotFound);

        await conversation.Gate.WaitAsync(cancellationToken);
        try
        {
            var userMessage = request.Message!.Trim();
            var turns = conversation.Snapshot().TakeLast(20)
                .Select(message => new GeminiTurn(message.Role, message.Content))
                .Append(new GeminiTurn("Buyer", userMessage))
                .ToArray();
            var generation = await gemini.GenerateAsync(turns, cancellationToken);
            var status = generation.Status switch
            {
                GeminiGenerationStatus.Succeeded => AssistantSendStatus.Succeeded,
                GeminiGenerationStatus.MissingConfiguration => AssistantSendStatus.MissingConfiguration,
                GeminiGenerationStatus.InvalidConfiguration => AssistantSendStatus.MissingConfiguration,
                GeminiGenerationStatus.RateLimited => AssistantSendStatus.RateLimited,
                GeminiGenerationStatus.EmptyResponse => AssistantSendStatus.EmptyResponse,
                GeminiGenerationStatus.Cancelled => AssistantSendStatus.Cancelled,
                _ => AssistantSendStatus.Unavailable
            };
            if (status != AssistantSendStatus.Succeeded || string.IsNullOrWhiteSpace(generation.Text))
            {
                return new(status);
            }

            var messages = conversation.Append(userMessage, generation.Text);
            return new(AssistantSendStatus.Succeeded, new(messages.User, messages.Assistant));
        }
        finally
        {
            conversation.Gate.Release();
        }
    }
}
