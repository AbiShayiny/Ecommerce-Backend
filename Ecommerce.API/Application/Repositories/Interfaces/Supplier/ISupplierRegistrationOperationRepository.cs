using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierRegistrationOperationRepository
{
    Task<SupplierRegistrationOperation?> GetByIdAsync(Guid operationId, CancellationToken cancellationToken);
    Task<SupplierRegistrationOperation?> GetTrackedByIdAsync(Guid operationId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierRegistrationOperationDocument>> GetDocumentsByOperationIdAsync(Guid operationId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierRegistrationOperationDocument>> GetTrackedDocumentsByOperationIdAsync(Guid operationId, CancellationToken cancellationToken);
    Task<SupplierRegistrationOperationDocument?> GetDocumentByStorageKeyAsync(string storageKey, CancellationToken cancellationToken);
    /// <summary>Adds an operation to the shared context without saving.</summary>
    Task AddAsync(SupplierRegistrationOperation operation, CancellationToken cancellationToken);
    /// <summary>Adds document reservations to the shared context without saving.</summary>
    Task AddDocumentsAsync(IEnumerable<SupplierRegistrationOperationDocument> documents, CancellationToken cancellationToken);
    /// <summary>Saves pending shared-context changes; transaction ownership remains with the caller.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
