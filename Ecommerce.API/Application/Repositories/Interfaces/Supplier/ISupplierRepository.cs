using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierRepository
{
    Task<SupplierEntity?> ReplaceCollectionInformationAsync(
        Guid applicationUserId, long tokenVersion, string address, string district, string? instructions,
        CancellationToken cancellationToken);

    Task<SupplierApprovalStatus?> ApplyApprovalDecisionAsync(
        SupplierApprovalAudit decision, CancellationToken cancellationToken);

    Task<SupplierEntity> AddAsync(
        SupplierEntity supplier,
        CancellationToken cancellationToken = default);

    Task<SupplierEntity?> GetByApplicationUserIdAsync(
        Guid applicationUserId,
        CancellationToken cancellationToken = default);
}
