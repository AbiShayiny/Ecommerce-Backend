namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class SupplierCategoryResponse
{
    public IReadOnlyList<int> CategoryIds { get; init; } = Array.Empty<int>();
}
