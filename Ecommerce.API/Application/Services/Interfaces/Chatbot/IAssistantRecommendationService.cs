using Ecommerce_Backend.Application.DTOs.Chatbot;

namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public enum AssistantRecommendationStatus
{
    Created,
    InvalidRequest,
    ProviderBusy,
    ProviderUnavailable,
    ProviderTimeout,
    InvalidProviderResponse,
    Conflict
}

public sealed record AssistantRecommendationResult(
    AssistantRecommendationStatus Status,
    string? Content = null,
    IReadOnlyList<AssistantProductRecommendationResponse>? Recommendations = null);

public interface IAssistantRecommendationService
{
    Task<AssistantRecommendationResult> RecommendAsync(
        string normalizedBuyerMessage,
        CancellationToken cancellationToken);
}
