using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Chatbot;

public sealed class AssistantConversationHistoryQuery
{
    public const int DefaultPageSize = 20;
    public const int MaximumPageSize = 100;

    [Range(1, MaximumPageSize)]
    public int PageSize { get; init; } = DefaultPageSize;

    [Range(1L, long.MaxValue)]
    public long? BeforeSequence { get; init; }
}
