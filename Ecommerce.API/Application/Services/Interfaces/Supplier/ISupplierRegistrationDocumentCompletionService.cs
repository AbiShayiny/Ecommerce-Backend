using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

/// <summary>
/// Internal capability for a future authorized orchestration layer. An operation GUID
/// does not establish authorization. Do not expose directly as a public endpoint.
/// After a failed or uncertain save, persistence must be reconciled using a fresh context.
/// Each valid call acquires the Windows-local operation lock before creating its fresh scope
/// or reading database state. Contention returns Busy. The scope is disposed before lock release.
/// Verified retries perform no database mutations or NIC-document content writes; lock acquisition
/// may create persistent coordination directories/files. All cooperating processes must use the
/// same local root and protocol; this does not establish multi-host coordination.
/// </summary>
public interface ISupplierRegistrationDocumentCompletionService
{
    Task<SupplierRegistrationDocumentCompletionResult> CompleteAsync(
        Guid operationId, SupplierIdentityDocumentType documentType,
        string originalExtension, CancellationToken cancellationToken);

    /// <summary>
    /// Internal orchestration only; never expose as an API endpoint. Borrows verified
    /// ownership without acquiring or disposing a lease. The owner must await this entire
    /// operation before releasing its lease; a liveness check cannot prevent concurrent disposal.
    /// Operation identity comes exclusively from the token, which is not caller authorization.
    /// </summary>
    Task<SupplierRegistrationDocumentCompletionResult> CompleteUnderLockAsync(
        SupplierRegistrationOperationLockToken ownershipToken,
        SupplierIdentityDocumentType documentType,
        string originalExtension,
        CancellationToken cancellationToken);
}
