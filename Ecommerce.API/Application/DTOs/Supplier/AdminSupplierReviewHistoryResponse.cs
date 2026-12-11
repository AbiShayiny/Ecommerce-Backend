using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class AdminSupplierReviewHistoryResponse
{
    public SupplierApprovalStatus PreviousApprovalStatus { get; init; }
    public SupplierApprovalStatus ResultingApprovalStatus { get; init; }
    public string? RejectionReason { get; init; }
    public Guid ReviewedByAdminId { get; init; }
    public DateTime ReviewedAtUtc { get; init; }
}
