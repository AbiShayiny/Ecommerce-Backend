using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminSupplierApprovalService(ISupplierRepository suppliers)
{
    public Task<SupplierApprovalStatus?> DecideAsync(
        int supplierId, Guid actorUserId, SupplierApprovalStatus status, CancellationToken cancellationToken)
    {
        if (status is not (SupplierApprovalStatus.Approved or SupplierApprovalStatus.Rejected))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        return suppliers.ApplyApprovalDecisionAsync(new SupplierApprovalAudit
        {
            Id = Guid.NewGuid(),
            SupplierId = supplierId,
            ActorUserId = actorUserId,
            PreviousStatus = SupplierApprovalStatus.Pending,
            NewStatus = status,
            OccurredAtUtc = DateTimeOffset.UtcNow
        }, cancellationToken);
    }
}
