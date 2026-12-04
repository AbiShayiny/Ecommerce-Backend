namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierCategoryReplacementOutcome
{
    Succeeded,
    AccessDenied,
    InvalidCategorySelection
}

public sealed class SupplierCategoryReplacementResult
{
    public required SupplierCategoryReplacementOutcome Outcome { get; init; }
}
