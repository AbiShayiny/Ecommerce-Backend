namespace Ecommerce_Backend.Domain.Entities.Category;

public sealed class Category
{
    public int Id { get; private set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public int? ParentCategoryId { get; set; }
    public bool IsActive { get; set; } = true;
    public Category? ParentCategory { get; private set; }
    public ICollection<Category> Subcategories { get; } = new List<Category>();
}
