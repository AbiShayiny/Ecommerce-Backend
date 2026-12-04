namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierRegistrationOutcome
{
    Succeeded,
    InvalidRequest,
    InvalidCategories,
    InvalidDocuments,
    Conflict,
    Busy,
    ReconciliationRequired
}

public sealed record SupplierRegistrationResult(SupplierRegistrationOutcome Outcome)
{
    public IReadOnlyDictionary<string, string[]> Errors { get; init; }
        = new Dictionary<string, string[]>();
}
