using System.Collections.Concurrent;
using Ecommerce_Backend.Application.DTOs.Chatbot;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

public sealed class InMemoryAssistantConversationStore
{
    private const int MaximumConversations = 1000;
    private readonly ConcurrentDictionary<Guid, ConversationState> conversations = new();

    public ConversationState Create(Guid userId)
    {
        while (conversations.Count >= MaximumConversations && conversations.Keys.FirstOrDefault() is { } oldest)
        {
            conversations.TryRemove(oldest, out _);
        }

        var state = new ConversationState(Guid.NewGuid(), userId, DateTimeOffset.UtcNow);
        conversations[state.Id] = state;
        return state;
    }

    public ConversationState? FindOwned(Guid userId, Guid conversationId) =>
        conversations.TryGetValue(conversationId, out var state) && state.UserId == userId ? state : null;

    public sealed class ConversationState(Guid id, Guid userId, DateTimeOffset createdAtUtc)
    {
        private readonly List<AssistantHistoryMessage> messages = [];
        public Guid Id { get; } = id;
        public Guid UserId { get; } = userId;
        public DateTimeOffset CreatedAtUtc { get; } = createdAtUtc;
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public IReadOnlyList<AssistantHistoryMessage> Snapshot()
        {
            lock (messages) return messages.ToArray();
        }

        public (AssistantHistoryMessage User, AssistantHistoryMessage Assistant) Append(
            string userText, string assistantText)
        {
            lock (messages)
            {
                var timestamp = DateTimeOffset.UtcNow;
                var next = messages.Count == 0 ? 1 : messages[^1].SequenceNumber + 1;
                var user = new AssistantHistoryMessage(Guid.NewGuid(), next, "Buyer", userText, timestamp);
                var assistant = new AssistantHistoryMessage(Guid.NewGuid(), next + 1, "Assistant", assistantText, timestamp);
                messages.Add(user);
                messages.Add(assistant);
                return (user, assistant);
            }
        }
    }
}
