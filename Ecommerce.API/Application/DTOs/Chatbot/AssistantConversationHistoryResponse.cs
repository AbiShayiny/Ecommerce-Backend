namespace Ecommerce_Backend.Application.DTOs.Chatbot;

public sealed record AssistantConversationHistoryResponse(
    Guid ConversationId,
    DateTime CreatedAtUtc,
    IReadOnlyList<AssistantMessageMetadataResponse> Messages,
    AssistantConversationHistoryPaginationResponse Pagination);

public sealed record AssistantConversationHistoryPaginationResponse(
    int PageSize,
    bool HasMore,
    long? NextBeforeSequence);
