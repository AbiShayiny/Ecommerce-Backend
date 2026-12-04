using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeServiceScope(string name, List<string> events) : IServiceScope, IAsyncDisposable, IServiceProvider
{
    internal readonly Dictionary<Type, object> Services = new();
    internal Exception? Failure;
    internal Action? BeforeDispose;
    internal Func<Task>? BeforeDisposeAsync;
    internal int Disposals;
    public IServiceProvider ServiceProvider => this;
    public object? GetService(Type type) => Services.GetValueOrDefault(type);
    public void Dispose() => throw new InvalidOperationException("Async disposal expected.");
    public async ValueTask DisposeAsync()
    {
        Disposals++;
        events.Add(name);
        BeforeDispose?.Invoke();
        if (BeforeDisposeAsync is not null) await BeforeDisposeAsync();
        if (Failure is not null) ThrowDisposalFailure(Failure);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void ThrowDisposalFailure(Exception failure) => throw failure;
}
