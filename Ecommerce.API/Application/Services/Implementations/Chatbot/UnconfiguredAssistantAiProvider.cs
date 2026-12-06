using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

public sealed class UnconfiguredAssistantAiProvider : IAssistantAiProvider
{
    public bool IsConfigured => false;

    public Task<AssistantAiResponse> GenerateAsync(
        AssistantAiRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw new AssistantAiProviderUnavailableException();
    }
}
