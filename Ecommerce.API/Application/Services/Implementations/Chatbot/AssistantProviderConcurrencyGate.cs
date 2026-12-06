using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

public sealed class AssistantProviderConcurrencyGate : IAssistantProviderConcurrencyGate
{
    public const int MaximumConcurrentRequests = 8;

    private readonly SemaphoreSlim _slots = new(MaximumConcurrentRequests, MaximumConcurrentRequests);

    public async Task<IDisposable?> TryAcquireAsync(CancellationToken cancellationToken)
    {
        if (!await _slots.WaitAsync(0, cancellationToken))
        {
            return null;
        }

        return new Permit(_slots);
    }

    private sealed class Permit(SemaphoreSlim slots) : IDisposable
    {
        private SemaphoreSlim? _slots = slots;

        public void Dispose() => Interlocked.Exchange(ref _slots, null)?.Release();
    }
}
