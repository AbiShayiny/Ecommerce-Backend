using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.Services.Implementations.Supplier;

public sealed class SupplierEligibilityService : ISupplierEligibilityService
{
    public SupplierEligibilityResult Evaluate(
        SupplierIdentityResult identity,
        SupplierEligibilityOperation operation)
    {
        if (identity is null || identity.Status != SupplierIdentityStatus.Resolved ||
            identity.SupplierId is not > 0 || identity.ApplicationUserId is not Guid userId ||
            userId == Guid.Empty || identity.ApprovalStatus is null)
        {
            return new SupplierEligibilityResult
            {
                IsAllowed = false,
                Operation = operation,
                Reason = "A resolved Supplier identity is required."
            };
        }

        var (allowed, reason) = (operation, identity.ApprovalStatus.Value) switch
        {
            (SupplierEligibilityOperation.AccessOwnProfile or SupplierEligibilityOperation.UpdateOwnProfile,
                SupplierApprovalStatus.Approved)
                => (true, "Supplier may access or update their own profile."),
            (SupplierEligibilityOperation.AccessOwnProfile or SupplierEligibilityOperation.UpdateOwnProfile,
                SupplierApprovalStatus.Pending)
                => (false, "Supplier approval is required to access or update this profile."),
            (SupplierEligibilityOperation.AccessOwnProfile or SupplierEligibilityOperation.UpdateOwnProfile,
                SupplierApprovalStatus.Rejected)
                => (false, "General profile access policy for Rejected Suppliers is not defined."),
            (SupplierEligibilityOperation.CreateProduct, SupplierApprovalStatus.Approved)
                => (true, "Supplier approval permits Product creation, subject to Product business rules."),
            (SupplierEligibilityOperation.CreateProduct,
                SupplierApprovalStatus.Pending or SupplierApprovalStatus.Rejected)
                => (false, "Product creation requires Supplier approval."),
            (SupplierEligibilityOperation.Reapply, SupplierApprovalStatus.Rejected)
                => (true, "Rejected Supplier may request reapplication."),
            (SupplierEligibilityOperation.ParticipateInBidding, SupplierApprovalStatus.Approved)
                => (true, "Supplier approval permits bidding, subject to quotation rules."),
            (SupplierEligibilityOperation.Reapply,
                SupplierApprovalStatus.Pending or SupplierApprovalStatus.Approved)
                => (false, "Only Rejected Suppliers may request reapplication."),
            _ => (false, "Unsupported eligibility operation or Supplier approval status.")
        };

        return new SupplierEligibilityResult
        {
            IsAllowed = allowed,
            Operation = operation,
            SupplierId = identity.SupplierId,
            ApprovalStatus = identity.ApprovalStatus,
            Reason = reason
        };
    }
}
