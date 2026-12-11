using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Category;

/// <summary>Category data shared by the catalog and Supplier category APIs.</summary>
public sealed class CategoryResponse
{
    public CategoryResponse() { }

    public CategoryResponse(int id, string code, string name, int? parentId, bool isActive)
    {
        Id = id;
        Code = code;
        Name = name;
        ParentId = parentId;
        IsActive = isActive;
    }

    public int Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int? ParentId { get; init; }

    // Kept as a JSON alias for clients of the Supplier category API.
    public int? ParentCategoryId { get => ParentId; init => ParentId = value; }

    public bool IsActive { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? RowVersion { get; init; }
}
