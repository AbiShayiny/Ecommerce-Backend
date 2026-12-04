namespace Ecommerce_Backend.Domain.Entities.Supplier;

/// <summary>Age alone never authorizes cleanup, including for unknown status values.</summary>
public enum SupplierRegistrationOperationStatus
{
    InProgress = 1,
    Committed = 2,
    ReconciliationRequired = 3,
    CleanupPending = 4,
    Cleaned = 5,
    ManualReview = 6
}
