using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Supplier;

public enum SupplierIdentityStatus
{
    Unauthenticated,
    MissingSubject,
    InvalidSubject,
    ProfileNotFound,
    Resolved
}

public sealed class SupplierIdentityResult
{
    public required SupplierIdentityStatus Status { get; init; }
    public Guid? ApplicationUserId { get; init; }
    public int? SupplierId { get; init; }
    public SupplierApprovalStatus? ApprovalStatus { get; init; }
}
