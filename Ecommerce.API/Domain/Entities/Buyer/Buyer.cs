using Ecommerce_Backend.Domain.Entities.Identity;

namespace Ecommerce_Backend.Domain.Entities.Buyer;

public sealed class Buyer
{
    public int Id { get; set; }
    public required string FullName { get; set; }
    public Guid ApplicationUserId { get; set; }
    public required string Phone { get; set; }
    public required string Address { get; set; }
    public required string District { get; set; }
    public ApplicationUser ApplicationUser { get; private set; } = null!;
}
