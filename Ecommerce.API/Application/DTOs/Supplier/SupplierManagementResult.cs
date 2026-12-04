namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierManagementOutcome
{
    Succeeded,
    NotFound,
    InvalidStatus,
    ConcurrencyConflict
}

public sealed class SupplierManagementResult
{
    public required SupplierManagementOutcome Outcome { get; init; }
    public SupplierManagementResponse? Response { get; init; }
}
