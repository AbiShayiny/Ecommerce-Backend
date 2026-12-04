using System.ComponentModel.DataAnnotations.Schema;

namespace Ecommerce_Backend.Domain.Entities.Category;

/// <summary>Shared product and Supplier category node.</summary>
public sealed class Category
{
    public const string ElectronicsCode = "electronics";

    public int Id { get; private set; }
    public string Code { get; set; } = string.Empty;
    public required string Name { get; set; }
    public string? Description { get; set; }
    public int? ParentId { get; set; }

    [NotMapped]
    public int? ParentCategoryId { get => ParentId; set => ParentId = value; }

    public bool IsActive { get; set; } = true;
    public byte[] RowVersion { get; private set; } = [];
    public Category? ParentCategory { get; private set; }
    public ICollection<Category> Subcategories { get; } = new List<Category>();
}
