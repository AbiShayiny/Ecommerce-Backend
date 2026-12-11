namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class ReorderProductImagesRequest
    {
        public IReadOnlyList<int> ImageIds { get; init; } = Array.Empty<int>();
    }
}
