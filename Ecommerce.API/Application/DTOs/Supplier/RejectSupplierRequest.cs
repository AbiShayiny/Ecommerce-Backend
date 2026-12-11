namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class RejectSupplierRequest
{
    public string RejectionReason { get; init; } = string.Empty;
}
