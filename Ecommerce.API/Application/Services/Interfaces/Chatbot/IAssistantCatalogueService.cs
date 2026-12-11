using Ecommerce_Backend.Application.DTOs.Chatbot;

namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public sealed record AssistantCatalogueLookup(
    IReadOnlyList<AssistantAiProductCandidate> Candidates);

public sealed record AssistantCatalogueRecommendationLookup(
    bool AllProductsStillEligible,
    IReadOnlyList<AssistantProductRecommendationResponse> Products);

public interface IAssistantCatalogueService
{
    Task<AssistantCatalogueLookup> SearchCandidatesAsync(
        string buyerMessage,
        CancellationToken cancellationToken);

    Task<AssistantCatalogueRecommendationLookup> GetCurrentRecommendationsAsync(
        IReadOnlyCollection<AssistantAiProductCandidate> originalCandidates,
        IReadOnlyCollection<int> productIds,
        CancellationToken cancellationToken);
}
