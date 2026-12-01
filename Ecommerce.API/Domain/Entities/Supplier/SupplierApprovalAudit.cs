using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Domain.Entities.Supplier;

public sealed class SupplierApprovalAudit
{
    public Guid Id { get; init; }
    public int SupplierId { get; init; }
    public Guid ActorUserId { get; init; }
    public SupplierApprovalStatus PreviousStatus { get; init; }
    public SupplierApprovalStatus NewStatus { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
}
