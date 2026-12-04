namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class ReplaceSupplierCategoriesRequest
{
    public required IReadOnlyCollection<int> CategoryIds { get; init; }
}
