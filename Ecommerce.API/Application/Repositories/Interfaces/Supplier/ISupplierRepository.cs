using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierRepository
{
    Task<(int TotalCount, IReadOnlyList<AdminSupplierListItemResponse> Items)> GetAdminPageAsync(
        AdminSupplierListQuery query, CancellationToken cancellationToken);
    Task<AdminSupplierDetailsResponse?> GetAdminDetailsAsync(
        int supplierId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierEntity>> GetPendingAsync(CancellationToken cancellationToken);
    Task<SupplierEntity?> GetByApplicationUserIdAsync(Guid applicationUserId, CancellationToken cancellationToken);
    Task<SupplierEntity?> GetTrackedByApplicationUserIdAsync(Guid applicationUserId, CancellationToken cancellationToken);
    Task<SupplierEntity?> GetByIdAsync(int supplierId, CancellationToken cancellationToken);
    Task<bool> ExistsByIdAsync(int supplierId, CancellationToken cancellationToken);
    Task<SupplierEntity?> GetTrackedByIdAsync(int supplierId, CancellationToken cancellationToken);
    Task<SupplierEntity> AddAsync(SupplierEntity supplier, CancellationToken cancellationToken);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
    Task<int> SaveReviewAsync(SupplierReviewHistory history, CancellationToken cancellationToken);
    Task<SupplierEntity?> ReplaceCollectionInformationAsync(
        Guid applicationUserId, long tokenVersion, string address, string district, string? instructions,
        CancellationToken cancellationToken);
    Task<(SupplierEntity? Supplier, bool VersionConflict)> ReplaceCollectionInformationVersionedAsync(
        Guid applicationUserId, long tokenVersion, byte[] expectedRowVersion, string address, string district,
        string? instructions, CancellationToken cancellationToken);
    Task<SupplierEntity?> GetCollectionInformationAsync(
        Guid applicationUserId, long tokenVersion, CancellationToken cancellationToken);
}
