namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed class AdminProductDiscoveryQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public string? ProductStatus { get; set; }
    public string? ModerationStatus { get; set; }
    public string? Search { get; set; }
    public int? CategoryId { get; set; }
    public int? SupplierId { get; set; }
}

public sealed record AdminProductDiscoveryItem(int ProductId, string ProductName, int CategoryId,
    decimal Price, int StockQuantity, string ProductStatus, string ModerationStatus,
    string? SuspensionReason, int SupplierId);

public sealed record AdminProductDiscoveryPage(IReadOnlyList<AdminProductDiscoveryItem> Items,
    int Page, int PageSize, int TotalCount, int TotalPages)
{
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page < TotalPages;
}
