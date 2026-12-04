using Ecommerce_Backend.Application.Services.Interfaces.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeStorage : ISupplierIdentityDocumentStorage
{
    internal SupplierIdentityDocumentStorageState State = SupplierIdentityDocumentStorageState.Absent;
    internal SupplierIdentityDocumentPromotionState PromotionState = SupplierIdentityDocumentPromotionState.None;
    internal int Stages;
    public Task<SupplierIdentityDocumentStorageState> InspectAsync(string key, CancellationToken ct) => Task.FromResult(State);
    public Task<SupplierIdentityDocumentPromotionState> InspectPromotionStateAsync(string key, CancellationToken ct) => Task.FromResult(PromotionState);
    public Task StageAsync(string key, Stream source, CancellationToken ct) { Stages++; return Task.CompletedTask; }
    public string GenerateStorageKey() => throw new NotSupportedException();
    public Task<string> StageAsync(Stream source, CancellationToken ct) => throw new NotSupportedException();
    public Task<Stream> OpenStagedReadAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task PromoteAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task<Stream> OpenReadAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task DeleteStagedAsync(string key, CancellationToken ct) => throw new NotSupportedException();
    public Task DeleteAsync(string key, CancellationToken ct) => throw new NotSupportedException();
}
