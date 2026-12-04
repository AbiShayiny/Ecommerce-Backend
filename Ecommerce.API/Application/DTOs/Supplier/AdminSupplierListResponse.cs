namespace Ecommerce_Backend.Application.DTOs.Supplier;

public sealed class AdminSupplierListResponse
{
    public IReadOnlyList<AdminSupplierListItemResponse> Items { get; init; } = Array.Empty<AdminSupplierListItemResponse>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public bool HasPreviousPage { get; init; }
    public bool HasNextPage { get; init; }
}
