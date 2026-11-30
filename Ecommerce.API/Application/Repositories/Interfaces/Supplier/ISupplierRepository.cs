using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierRepository
{
    /// <summary>Saves the Supplier profile using the shared context and returns it with its generated ID.</summary>
    Task<SupplierEntity> AddAsync(
        SupplierEntity supplier,
        CancellationToken cancellationToken);

    /// <summary>Returns the untracked profile linked to the Identity user, or null if none exists.</summary>
    Task<SupplierEntity?> GetByApplicationUserIdAsync(
        Guid applicationUserId,
        CancellationToken cancellationToken);
}
