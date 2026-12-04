using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Domain.Entities.Supplier;

public sealed class Supplier
{
    public const int MaximumRejectionReasonLength = 1000;

    public int Id { get; private set; }
    public required Guid ApplicationUserId { get; init; }
    public ApplicationUser ApplicationUser { get; private set; } = null!;
    public required string BusinessName { get; set; }
    public required string OwnerContactName { get; set; }
    public required string Phone { get; set; }
    public required string District { get; set; }
    public string? CompanyDescription { get; set; }
    public required string BusinessRegistrationNumber { get; set; }
    public required string BusinessType { get; set; }
    public required string BusinessOfficialMail { get; set; }
    public required string BusinessAddress { get; set; }
    public required string CityOrTown { get; set; }
    public required string OwnerResidentialAddress { get; set; }
    public required string OwnerNicNumber { get; set; }
    public required string OwnerMobileNumber { get; set; }
    public SupplierApprovalStatus ApprovalStatus { get; private set; } = SupplierApprovalStatus.Pending;
    public string? RejectionReason { get; private set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    public void Reject(string rejectionReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rejectionReason);

        var normalizedReason = rejectionReason.Trim();
        if (normalizedReason.Length > MaximumRejectionReasonLength)
        {
            throw new ArgumentException(
                $"Rejection reason must not exceed {MaximumRejectionReasonLength} characters.",
                nameof(rejectionReason));
        }

        if (ApprovalStatus != SupplierApprovalStatus.Pending)
        {
            throw new InvalidOperationException("Only a Pending Supplier can be rejected.");
        }

        ApprovalStatus = SupplierApprovalStatus.Rejected;
        RejectionReason = normalizedReason;
    }

    public void Approve()
    {
        if (ApprovalStatus is not (SupplierApprovalStatus.Pending or SupplierApprovalStatus.Rejected))
        {
            throw new InvalidOperationException("Only a Pending or Rejected Supplier can be approved.");
        }

        ApprovalStatus = SupplierApprovalStatus.Approved;
        RejectionReason = null;
    }

    public void Reapply()
    {
        if (ApprovalStatus != SupplierApprovalStatus.Rejected || string.IsNullOrWhiteSpace(RejectionReason))
        {
            throw new InvalidOperationException("Only a validly Rejected Supplier can reapply.");
        }

        ApprovalStatus = SupplierApprovalStatus.Pending;
        RejectionReason = null;
    }
}
