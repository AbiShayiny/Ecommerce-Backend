namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierProfileOperationOutcome
{
    Succeeded,
    Unauthenticated,
    AccessDenied,
    NotFound,
    PreconditionFailed
}

public sealed class SupplierProfileOperationResult
{
    public required SupplierProfileOperationOutcome Outcome { get; init; }
    public SupplierProfileResponse? Profile { get; init; }
    public byte[]? RowVersion { get; init; }
}
