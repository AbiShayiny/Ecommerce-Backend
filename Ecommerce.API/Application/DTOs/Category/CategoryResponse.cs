using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Category;

public sealed record CategoryResponse(int Id, string Code, string Name, int? ParentId, bool IsActive)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? RowVersion { get; init; }
}
