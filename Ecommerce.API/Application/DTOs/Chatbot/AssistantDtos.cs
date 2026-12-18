using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Chatbot;

public sealed class AssistantMessageRequest
{
    [Required]
    [StringLength(2000, MinimumLength = 1)]
    public string? Message { get; init; }
}

public sealed record AssistantConversationCreated(Guid ConversationId, DateTimeOffset CreatedAtUtc);

public sealed record AssistantHistoryResponse(
    Guid ConversationId,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<AssistantHistoryMessage> Messages,
    AssistantHistoryPagination Pagination);

public sealed record AssistantHistoryMessage(
    Guid MessageId,
    long SequenceNumber,
    string Role,
    string Content,
    DateTimeOffset CreatedAtUtc);

public sealed record AssistantHistoryPagination(
    int PageSize,
    bool HasMore,
    long? NextBeforeSequence);

public sealed record AssistantSendResponse(
    AssistantHistoryMessage UserMessage,
    AssistantHistoryMessage AssistantMessage);
