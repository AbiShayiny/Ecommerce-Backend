using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Domain.Entities.Supplier;

public sealed class Supplier
{
    public int Id { get; set; }
    public required string BusinessName { get; set; }
    public required string OwnerContactName { get; set; }
    public Guid ApplicationUserId { get; set; }
    public required string Phone { get; set; }
    public required string District { get; set; }
    public required string Address { get; set; }
    public string? CollectionAddress { get; private set; }
    public string? CollectionDistrict { get; private set; }
    public string? CollectionInstructions { get; private set; }
    public DateTimeOffset? CollectionDetailsAttestedAtUtc { get; private set; }
    public SupplierApprovalStatus ApprovalStatus { get; private set; } = SupplierApprovalStatus.Pending;
    public ApplicationUser ApplicationUser { get; private set; } = null!;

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
