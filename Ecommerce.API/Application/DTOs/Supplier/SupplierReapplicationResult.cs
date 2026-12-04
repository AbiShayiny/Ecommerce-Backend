namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierReapplicationOutcome
{
    Accepted = 1,
    InvalidRequest = 2,
    InvalidDocuments = 3,
    InvalidCategories = 4,
    InvalidCredentials = 5,
    IneligibleAccount = 6,
    InvalidStatus = 7,
    Conflict = 8,
    Busy = 9,
    Unavailable = 10
}

public sealed record SupplierReapplicationResult(SupplierReapplicationOutcome Outcome)
{
    public SupplierReapplicationResponse? Response { get; init; }
    public IReadOnlyDictionary<string, string[]> Errors { get; init; }
        = new Dictionary<string, string[]>();
}
