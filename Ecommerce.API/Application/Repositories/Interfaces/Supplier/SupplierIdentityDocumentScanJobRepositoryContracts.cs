namespace Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;

public enum SupplierIdentityDocumentScanJobClaimStatus
{
    Claimed = 1,
    NotFound = 2,
    NotDue = 3,
    ConcurrencyConflict = 4
}

public sealed record SupplierIdentityDocumentScanJobLease(
    int ScanJobId,
    int SupplierIdentityDocumentId,
    int AttemptCount,
    Guid LeaseId,
    DateTime LeaseExpiresAtUtc,
    byte[] RowVersion);

public sealed record SupplierIdentityDocumentScanJobClaimResult(
    SupplierIdentityDocumentScanJobClaimStatus Status,
    SupplierIdentityDocumentScanJobLease? Lease);

public enum SupplierIdentityDocumentScanJobMutationOutcome
{
    Updated = 1,
    NotFound = 2,
    LeaseNotOwned = 3,
    ConcurrencyConflict = 4,
    ManualReview = 5
}

public sealed record SupplierIdentityDocumentScanJobRecoveryResult(
    int RecoveredCount,
    int ConcurrencyConflictCount);

public enum SupplierIdentityDocumentScanPromotionDecision
{
    Verified = 1,
    IntegrityMismatch = 2,
    StorageAmbiguous = 3,
    PromotionFailed = 4
}

public enum SupplierIdentityDocumentScanFinalizationOutcome
{
    Completed = 1,
    DocumentFailed = 2,
    ManualReview = 3,
    PromotionFailed = 4,
    NotFound = 5,
    LeaseNotOwned = 6,
    DocumentMismatch = 7,
    DocumentNotPending = 8,
    ConcurrencyConflict = 9,
    PersistenceFailure = 10
}
