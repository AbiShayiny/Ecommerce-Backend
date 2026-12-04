namespace Ecommerce_Backend.Application.DTOs.Category;

public sealed class CategoryResponse
{
    public int Id { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public int? ParentCategoryId { get; init; }
    public bool IsActive { get; init; }
}
