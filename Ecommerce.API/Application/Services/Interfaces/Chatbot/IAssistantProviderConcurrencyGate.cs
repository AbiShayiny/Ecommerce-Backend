namespace Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

public interface IAssistantProviderConcurrencyGate
{
    Task<IDisposable?> TryAcquireAsync(CancellationToken cancellationToken);
}
