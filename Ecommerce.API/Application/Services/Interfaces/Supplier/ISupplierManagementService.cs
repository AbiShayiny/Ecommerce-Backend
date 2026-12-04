using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierManagementService
{
    Task<AdminSupplierListResponse> GetAdminListAsync(
        AdminSupplierListQuery query, CancellationToken cancellationToken);
    Task<AdminSupplierDetailsResponse?> GetAdminDetailsAsync(
        int supplierId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierManagementResponse>> GetPendingAsync(CancellationToken cancellationToken);
    Task<SupplierManagementResult> ApproveAsync(
        int supplierId, Guid reviewerAdminId, CancellationToken cancellationToken);
    Task<SupplierManagementResult> RejectAsync(
        int supplierId, string rejectionReason, Guid reviewerAdminId, CancellationToken cancellationToken);
}
