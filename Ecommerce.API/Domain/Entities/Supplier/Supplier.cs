using System.ComponentModel.DataAnnotations.Schema;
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

    // Nullable only to represent develop-era profiles that predate verified identity fields.
    // Registration validation requires all fields for new Supplier records.
    public string? CompanyDescription { get; set; }
    public string? BusinessRegistrationNumber { get; set; }
    public string? BusinessType { get; set; }
    public string? BusinessOfficialMail { get; set; }
    public string BusinessAddress { get; set; } = string.Empty;
    public string? CityOrTown { get; set; }
    public string? OwnerResidentialAddress { get; set; }
    public string? OwnerNicNumber { get; set; }
    public string? OwnerMobileNumber { get; set; }

    // Compatibility alias for develop code and clients. Both names use the existing Address column.
    [NotMapped]
    public string Address { get => BusinessAddress; set => BusinessAddress = value; }

    public string? CollectionAddress { get; private set; }
    public string? CollectionDistrict { get; private set; }
    public string? CollectionInstructions { get; private set; }
    public DateTimeOffset? CollectionDetailsAttestedAtUtc { get; private set; }
    public SupplierApprovalStatus ApprovalStatus { get; private set; } = SupplierApprovalStatus.Pending;
    public string? RejectionReason { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Reject(string rejectionReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rejectionReason);
        var normalizedReason = rejectionReason.Trim();
        if (normalizedReason.Length > MaximumRejectionReasonLength)
        {
            throw new ArgumentException($"Rejection reason must not exceed {MaximumRejectionReasonLength} characters.",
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
        if (ApprovalStatus != SupplierApprovalStatus.Pending)
        {
            throw new InvalidOperationException("Only a Pending Supplier can be approved.");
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

    internal bool ReplaceCollectionInformation(
        string address, string district, string? instructions, DateTimeOffset attestedAt)
    {
        if (CollectionDetailsAttestedAtUtc.HasValue && CollectionAddress == address &&
            CollectionDistrict == district && CollectionInstructions == instructions)
        {
            return false;
        }

        CollectionAddress = address;
        CollectionDistrict = district;
        CollectionInstructions = instructions;
        CollectionDetailsAttestedAtUtc = attestedAt.ToUniversalTime();
        return true;
    }
}
