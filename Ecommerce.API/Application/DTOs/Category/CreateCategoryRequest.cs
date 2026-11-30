namespace Ecommerce_Backend.Application.DTOs.Category;

public sealed record CreateCategoryRequest(string Code, string Name, int ParentId);
