namespace Ecommerce_Backend.Application.DTOs.Category;

public sealed class CreateCategoryRequest
{
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int? ParentCategoryId { get; init; }
}
