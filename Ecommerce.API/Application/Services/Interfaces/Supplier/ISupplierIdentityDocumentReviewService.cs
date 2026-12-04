using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierIdentityDocumentReviewService
{
    Task<SupplierIdentityDocumentReviewResult> RetrieveAsync(
        int supplierId,
        SupplierIdentityDocumentType documentType,
        Guid authenticatedAdminId,
        CancellationToken cancellationToken);
}
