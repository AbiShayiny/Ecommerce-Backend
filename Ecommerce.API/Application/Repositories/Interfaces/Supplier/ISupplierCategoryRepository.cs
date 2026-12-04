using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierCategoryRepository
{
    Task<IReadOnlyList<SupplierCategory>> GetBySupplierIdAsync(int supplierId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierCategory>> GetTrackedBySupplierIdAsync(int supplierId, CancellationToken cancellationToken);
    Task AddRangeAsync(IEnumerable<SupplierCategory> associations, CancellationToken cancellationToken);
    void RemoveRange(IEnumerable<SupplierCategory> associations);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
