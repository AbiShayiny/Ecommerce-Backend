namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierRegistrationDocumentCompletionOutcome
{
    Completed,
    InvalidRequest,
    OperationNotFound,
    InvalidOperationState,
    ReservationNotFound,
    AlreadyCompleted,
    InvalidContent,
    ContentUnavailable,
    AlreadyCompletedVerified,
    IntegrityFailure,
    Busy
}

public sealed class SupplierRegistrationDocumentCompletionResult
{
    public required SupplierRegistrationDocumentCompletionOutcome Outcome { get; init; }
}
