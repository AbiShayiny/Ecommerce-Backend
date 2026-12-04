using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierIdentityDocumentRepository
{
    Task<SupplierIdentityDocument?> GetByIdAsync(int documentId, CancellationToken cancellationToken);
    Task<SupplierIdentityDocument?> GetBySupplierAndTypeAsync(
        int supplierId, SupplierIdentityDocumentType documentType, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierIdentityDocument>> GetBySupplierIdAsync(int supplierId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierIdentityDocument>> GetTrackedBySupplierIdAsync(int supplierId, CancellationToken cancellationToken);
    Task AddRangeAsync(IEnumerable<SupplierIdentityDocument> documents, CancellationToken cancellationToken);
    void RemoveRange(IEnumerable<SupplierIdentityDocument> documents);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
