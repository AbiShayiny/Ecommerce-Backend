using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Product
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class ReorderProductImagesRequest
    {
        [JsonRequired]
        public IReadOnlyList<int>? ImageIds { get; init; }
    }
}
