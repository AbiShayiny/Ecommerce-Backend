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
