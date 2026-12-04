using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierIdentityDocumentScanCoordinator
{
    Task<SupplierIdentityDocumentScanCoordinatorResult> ProcessAsync(
        SupplierIdentityDocumentScanJobLease lease,
        CancellationToken cancellationToken);
}
