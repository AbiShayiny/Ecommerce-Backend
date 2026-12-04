using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public interface ISupplierIdentityDocumentScanJobRepository
{
    Task AddRangeAsync(
        IEnumerable<SupplierIdentityDocumentScanJob> scanJobs,
        CancellationToken cancellationToken);

    /// <summary>
    /// Backfills missing jobs for Pending documents only when their metadata is tied to a
    /// committed registration operation. Invalid or ambiguous legacy records remain untouched.
    /// </summary>
    Task<int> ReconcileLegacyPendingDocumentsAsync(DateTime nowUtc, CancellationToken cancellationToken);

    Task<IReadOnlyList<int>> GetDueJobIdsAsync(DateTime nowUtc, CancellationToken cancellationToken);

    Task<SupplierIdentityDocumentScanJobClaimResult> TryClaimDueJobAsync(
        int scanJobId,
        DateTime nowUtc,
        CancellationToken cancellationToken);

    Task<SupplierIdentityDocumentScanJobRecoveryResult> RecoverExpiredLeasesAsync(
        DateTime nowUtc,
        CancellationToken cancellationToken);

    Task<SupplierIdentityDocumentScanJobMutationOutcome> CompleteAsync(
        int scanJobId,
        Guid leaseId,
        DateTime nowUtc,
        CancellationToken cancellationToken);

    Task<SupplierIdentityDocumentScanJobMutationOutcome> RecordFailureAsync(
        int scanJobId,
        Guid leaseId,
        DateTime nowUtc,
        SupplierIdentityDocumentScanJobFailureCode failureCode,
        bool transient,
        CancellationToken cancellationToken);

    Task<bool> OwnsActiveLeaseAsync(
        int scanJobId,
        int supplierIdentityDocumentId,
        Guid leaseId,
        DateTime nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Holds SQL Server update locks on the job and document rows while performing the
    /// filesystem promotion callback and atomically persisting document status plus job state.
    /// </summary>
    Task<SupplierIdentityDocumentScanFinalizationOutcome> FinalizeCleanScanAsync(
        int scanJobId,
        SupplierIdentityDocument expectedDocument,
        Guid leaseId,
        Func<CancellationToken, Task<SupplierIdentityDocumentScanPromotionDecision>> promoteAndVerifyFinalContent,
        CancellationToken cancellationToken);

    Task<SupplierIdentityDocumentScanFinalizationOutcome> FailDocumentAsync(
        int scanJobId,
        SupplierIdentityDocument expectedDocument,
        Guid leaseId,
        SupplierIdentityDocumentScanJobFailureCode failureCode,
        CancellationToken cancellationToken);
}
