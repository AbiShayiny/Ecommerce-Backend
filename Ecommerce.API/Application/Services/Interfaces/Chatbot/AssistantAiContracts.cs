namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public sealed record AssistantAiMessageContext(string Role, string Content);

public sealed record AssistantAiProductSpecification(string Key, string Value);

public sealed record AssistantAiProductCandidate(
    int ProductId,
    string Name,
    string Description,
    string Category,
    decimal Price,
    bool IsInStock,
    int WarrantyDurationMonths,
    IReadOnlyList<AssistantAiProductSpecification> Specifications);

public sealed record AssistantAiRequest(
    string TrustedInstructions,
    string BuyerMessage,
    IReadOnlyList<AssistantAiMessageContext> History,
    IReadOnlyList<AssistantAiProductCandidate> CatalogueCandidates);

public sealed record AssistantAiResponse(
    string? Content,
    IReadOnlyList<int>? RecommendedProductIds);

public interface IAssistantAiProvider
{
    bool IsConfigured { get; }

    Task<AssistantAiResponse> GenerateAsync(
        AssistantAiRequest request,
        CancellationToken cancellationToken);
}

public sealed class AssistantAiProviderUnavailableException : Exception
{
    public AssistantAiProviderUnavailableException()
        : base("No approved Assistant AI provider is configured.")
    {
    }
}

public sealed class AssistantAiProviderTimeoutException : Exception
{
    public AssistantAiProviderTimeoutException()
        : base("The Assistant AI provider timed out.")
    {
    }
}

public sealed class AssistantAiProviderThrottledException : Exception
{
    public AssistantAiProviderThrottledException()
        : base("The Assistant AI provider is throttling requests.")
    {
    }
}

public sealed class AssistantAiProviderResponseException : Exception
{
    public AssistantAiProviderResponseException()
        : base("The Assistant AI provider returned an unusable response.")
    {
    }
}
