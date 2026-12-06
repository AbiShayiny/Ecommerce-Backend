using System.Collections.Concurrent;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

public sealed class IntegrationAssistantAiProvider : IAssistantAiProvider
{
    private readonly ConcurrentQueue<AssistantAiRequest> _requests = new();
    private Func<AssistantAiRequest, CancellationToken, Task<AssistantAiResponse>> _handler = DefaultResponseAsync;

    public bool IsConfigured => true;
    public int CallCount => _requests.Count;
    public IReadOnlyList<AssistantAiRequest> Requests => _requests.ToArray();

    public void Reset()
    {
        while (_requests.TryDequeue(out _)) { }
        Volatile.Write(ref _handler, DefaultResponseAsync);
    }

    public void SetResponse(AssistantAiResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Volatile.Write(ref _handler, (_, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(response);
        });
    }

    public void SetFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Volatile.Write(ref _handler, (_, _) => Task.FromException<AssistantAiResponse>(exception));
    }

    public void SetHandler(Func<AssistantAiRequest, CancellationToken, Task<AssistantAiResponse>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        Volatile.Write(ref _handler, handler);
    }

    public Task<AssistantAiResponse> GenerateAsync(
        AssistantAiRequest request,
        CancellationToken cancellationToken)
    {
        _requests.Enqueue(request);
        var handler = Volatile.Read(ref _handler);
        return handler(request, cancellationToken);
    }

    private static Task<AssistantAiResponse> DefaultResponseAsync(
        AssistantAiRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ids = request.CatalogueCandidates.Take(3).Select(candidate => candidate.ProductId).ToArray();
        var content = ids.Length == 0
            ? "I could not find an eligible in-stock product matching those requirements."
            : "I found current catalogue options that match your request. The Product cards show their current price and availability.";
        return Task.FromResult(new AssistantAiResponse(content, ids));
    }
}
