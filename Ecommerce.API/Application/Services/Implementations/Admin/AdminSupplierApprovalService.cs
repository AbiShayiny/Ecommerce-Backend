using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

/// <summary>Compatibility facade for the develop approval-status route.</summary>
public sealed class AdminSupplierApprovalService(ISupplierManagementService supplierManagement)
{
    public Task<SupplierManagementResult> DecideAsync(
        int supplierId,
        Guid actorUserId,
        SupplierApprovalStatus status,
        string? rejectionReason,
        CancellationToken cancellationToken)
    {
        return status switch
        {
            SupplierApprovalStatus.Approved => supplierManagement.ApproveAsync(
                supplierId, actorUserId, cancellationToken),
            SupplierApprovalStatus.Rejected when !string.IsNullOrWhiteSpace(rejectionReason) =>
                supplierManagement.RejectAsync(supplierId, rejectionReason, actorUserId, cancellationToken),
            _ => Task.FromResult(new SupplierManagementResult
            {
                Outcome = SupplierManagementOutcome.InvalidStatus
            })
        };
    }
}
