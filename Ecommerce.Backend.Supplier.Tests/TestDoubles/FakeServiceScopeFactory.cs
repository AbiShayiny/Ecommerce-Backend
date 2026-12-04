using Microsoft.Extensions.DependencyInjection;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeServiceScopeFactory : IServiceScopeFactory
{
    internal readonly Queue<FakeServiceScope> Scopes = new();
    internal int Creations;
    public IServiceScope CreateScope()
    {
        Creations++;
        return Scopes.Dequeue();
    }
}
