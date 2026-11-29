namespace Ecommerce_Backend.Domain.Entities.Category;

public sealed class Category
{
    public const string ElectronicsCode = "electronics";

    public int Id { get; private set; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? ParentId { get; set; }
    public bool IsActive { get; set; } = true;
    public byte[] RowVersion { get; private set; } = [];
}
