using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Product
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class ProductSpecificationDto
    {
        public required string Key { get; init; }
        public required string Value { get; init; }
    }
}
