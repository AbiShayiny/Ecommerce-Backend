namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierRegistrationDocumentUploadOutcome
{
    Completed,
    AlreadyCompletedVerified,
    ContentConflict,
    InvalidContent,
    Busy,
    InvalidRequest,
    OperationNotFound,
    ReservationNotFound,
    InvalidOperationState,
    IntegrityFailure,
    ReconciliationRequired
}

public sealed class SupplierRegistrationDocumentUploadResult
{
    public required SupplierRegistrationDocumentUploadOutcome Outcome { get; init; }
}
