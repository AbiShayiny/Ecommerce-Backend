namespace Ecommerce_Backend.Application.DTOs.Chatbot;

public sealed record AssistantMessageMetadataResponse(
    Guid MessageId,
    long SequenceNumber,
    string Role,
    string Content,
    DateTime CreatedAtUtc);

public sealed record AssistantProductRecommendationResponse(
    int ProductId,
    string Name,
    string Category,
    decimal Price,
    bool IsInStock,
    int WarrantyDurationMonths,
    string? ImageUrl);

public sealed record AssistantMessageSubmissionResponse(
    Guid ConversationId,
    AssistantMessageMetadataResponse BuyerMessage,
    AssistantMessageMetadataResponse AssistantMessage,
    IReadOnlyList<AssistantProductRecommendationResponse> Recommendations);
