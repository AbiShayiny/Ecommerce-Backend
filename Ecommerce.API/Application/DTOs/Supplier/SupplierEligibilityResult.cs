using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class SupplierEligibilityResult
{
    public required bool IsAllowed { get; init; }
    public required SupplierEligibilityOperation Operation { get; init; }
    public int? SupplierId { get; init; }
    public SupplierApprovalStatus? ApprovalStatus { get; init; }
    public required string Reason { get; init; }
}
