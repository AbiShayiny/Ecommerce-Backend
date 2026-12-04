namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class AdminSupplierCategoryResponse
{
    public int CategoryId { get; init; }
    public required string CategoryName { get; init; }
    public bool IsActive { get; init; }
}
