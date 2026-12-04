using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

/// <summary>
/// Internal orchestration only; do not expose directly as an API endpoint. An operation GUID
/// is not authorization. A future approved boundary must authorize access. The caller owns
/// the source stream; it is consumed once from its current position without seeking or disposal.
/// </summary>
public interface ISupplierRegistrationDocumentUploadService
{
    Task<SupplierRegistrationDocumentUploadResult> UploadAsync(
        Guid operationId, SupplierIdentityDocumentType documentType,
        string originalExtension, Stream source, CancellationToken cancellationToken);
}
