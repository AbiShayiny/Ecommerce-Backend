using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce.Backend.Supplier.Tests.TestDoubles;

internal sealed class FakeRepository : ISupplierRegistrationOperationRepository
{
    internal SupplierRegistrationOperation Operation = new()
    {
        Id = Guid.NewGuid(), CreatedAtUtc = DateTime.UtcNow, LastActivityAtUtc = DateTime.UtcNow
    };
    internal SupplierRegistrationOperationDocument Document;
    internal Exception? SaveFailure;
    internal Func<CancellationToken, Task>? BeforeSave;
    internal int Saves;
    internal FakeRepository() => Document = new()
    {
        OperationId = Operation.Id, DocumentType = SupplierIdentityDocumentType.NicFront, StorageKey = new string('a', 64)
    };
    public Task<SupplierRegistrationOperation?> GetByIdAsync(Guid id, CancellationToken ct) => Task.FromResult<SupplierRegistrationOperation?>(Operation);
    public Task<SupplierRegistrationOperation?> GetTrackedByIdAsync(Guid id, CancellationToken ct) => GetByIdAsync(id, ct);
    public Task<IReadOnlyList<SupplierRegistrationOperationDocument>> GetDocumentsByOperationIdAsync(Guid id, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<SupplierRegistrationOperationDocument>>([Document]);
    public Task<IReadOnlyList<SupplierRegistrationOperationDocument>> GetTrackedDocumentsByOperationIdAsync(Guid id, CancellationToken ct)
        => GetDocumentsByOperationIdAsync(id, ct);
    public Task<SupplierRegistrationOperationDocument?> GetDocumentByStorageKeyAsync(string key, CancellationToken ct)
        => Task.FromResult<SupplierRegistrationOperationDocument?>(Document);
    public Task AddAsync(SupplierRegistrationOperation operation, CancellationToken ct) => throw new NotSupportedException();
    public Task AddDocumentsAsync(IEnumerable<SupplierRegistrationOperationDocument> documents, CancellationToken ct) => throw new NotSupportedException();
    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        Saves++;
        if (BeforeSave is not null) await BeforeSave(ct);
        if (SaveFailure is not null) ThrowSaveFailure(SaveFailure);
        return 1;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void ThrowSaveFailure(Exception failure) => throw failure;
}
