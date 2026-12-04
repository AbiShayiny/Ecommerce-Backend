namespace Ecommerce_Backend.Application.DTOs.Category;

public sealed class UpdateCategoryRequest
{
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
}
