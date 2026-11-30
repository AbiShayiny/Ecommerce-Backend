using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierRepository
{
    Task<SupplierEntity> AddAsync(
        SupplierEntity supplier,
        CancellationToken cancellationToken = default);

    Task<SupplierEntity?> GetByApplicationUserIdAsync(
        Guid applicationUserId,
        CancellationToken cancellationToken = default);
}
