using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class RegisterSupplierResponse
{
    public SupplierApprovalStatus ApprovalStatus { get; init; } = SupplierApprovalStatus.Pending;
    public string Message { get; init; } = "Registration submitted for Admin approval.";
}
