using Ecommerce_Backend.Domain.Entities.Identity;

namespace Ecommerce_Backend.Domain.Entities.Buyer;

public sealed class Buyer
{
    public int Id { get; set; }
    public string? FullName { get; set; }
    public Guid ApplicationUserId { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? District { get; set; }
    public ApplicationUser ApplicationUser { get; private set; } = null!;

    internal bool ReplaceProfile(string fullName, string phone, string address, string district)
    {
        if (FullName == fullName && Phone == phone && Address == address && District == district)
        {
            return false;
        }

        FullName = fullName;
        Phone = phone;
        Address = address;
        District = district;
        return true;
    }
}
