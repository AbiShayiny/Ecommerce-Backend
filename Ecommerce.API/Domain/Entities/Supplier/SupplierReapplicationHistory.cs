using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Domain.Entities.Supplier;

/// <summary>An append-only Supplier reapplication event. It is not an Admin review record.</summary>
public sealed class SupplierReapplicationHistory
{
    public long Id { get; private set; }
    public required int SupplierId { get; init; }
    public required Guid OperationId { get; init; }
    public required SupplierApprovalStatus PreviousApprovalStatus { get; init; }
    public required SupplierApprovalStatus ResultingApprovalStatus { get; init; }
    public string? PreviousRejectionReason { get; init; }
    public required DateTime ReappliedAtUtc { get; init; }
}
