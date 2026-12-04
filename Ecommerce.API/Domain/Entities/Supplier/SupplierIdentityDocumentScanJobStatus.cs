namespace Ecommerce_Backend.Domain.Entities.Supplier;

public enum SupplierIdentityDocumentScanJobStatus
{
    Queued = 1,
    Leased = 2,
    RetryScheduled = 3,
    Completed = 4,
    ManualReview = 5
}
