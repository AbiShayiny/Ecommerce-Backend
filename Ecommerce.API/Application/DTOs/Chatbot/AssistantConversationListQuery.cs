namespace Ecommerce_Backend.Application.DTOs.Chatbot;

public sealed class AssistantConversationListQuery
{
    public const int MaximumPageSize = 100;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed record AssistantConversationListItem(Guid ConversationId, DateTime CreatedAtUtc);
public sealed record AssistantConversationListResponse(
    IReadOnlyList<AssistantConversationListItem> Items, int Page, int PageSize, int TotalCount, int TotalPages);
