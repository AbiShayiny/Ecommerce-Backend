namespace Ecommerce_Backend.Application.DTOs.Category;

/// <summary>Creates a category under the Electronics root or one of its children.</summary>
public sealed class CreateCategoryRequest
{
    public CreateCategoryRequest() { }

    public CreateCategoryRequest(string code, string name, int parentId)
    {
        Code = code;
        Name = name;
        ParentId = parentId;
    }

    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int? ParentId { get; init; }
    public int? ParentCategoryId { get => ParentId; init => ParentId = value; }
}
