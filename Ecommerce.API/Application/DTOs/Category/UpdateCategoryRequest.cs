using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Category;

public sealed class UpdateCategoryRequest
{
    public UpdateCategoryRequest() { }

    public UpdateCategoryRequest(string name, int? parentId, bool isActive, byte[] rowVersion)
    {
        Name = name;
        ParentId = parentId;
        IsActive = isActive;
        RowVersion = rowVersion;
    }

    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int? ParentId { get; init; }
    public int? ParentCategoryId { get => ParentId; init => ParentId = value; }

    [JsonRequired]
    public bool IsActive { get; init; }

    [JsonRequired]
    public byte[] RowVersion { get; init; } = [];
}
