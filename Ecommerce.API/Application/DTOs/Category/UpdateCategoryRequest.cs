using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Category;

public sealed record UpdateCategoryRequest(string Name, int? ParentId, [property: JsonRequired] bool IsActive, byte[] RowVersion);
