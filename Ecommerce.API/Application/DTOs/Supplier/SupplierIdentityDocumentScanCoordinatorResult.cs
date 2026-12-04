using Ecommerce_Backend.Domain.Entities.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierIdentityDocumentScanCoordinatorOutcome
{
    Completed = 1,
    DocumentFailed = 2,
    RetryScheduled = 3,
    ManualReview = 4,
    LeaseLost = 5,
    DocumentNotFound = 6,
    ConcurrencyConflict = 7,
    PromotionFailed = 8,
    PersistenceFailure = 9
}

public sealed record SupplierIdentityDocumentScanCoordinatorResult
{
    public required SupplierIdentityDocumentScanCoordinatorOutcome Outcome { get; init; }
    public SupplierIdentityDocumentScanJobFailureCode? FailureCode { get; init; }
}
