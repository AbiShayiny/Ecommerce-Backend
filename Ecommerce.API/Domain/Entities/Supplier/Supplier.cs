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
    public SupplierApprovalStatus ApprovalStatus { get; private set; } = SupplierApprovalStatus.Pending;
    public ApplicationUser ApplicationUser { get; private set; } = null!;
}
