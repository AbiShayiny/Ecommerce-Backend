using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;

namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminProductModerationDiscoveryQuery : IValidatableObject
{
    [Range(1, int.MaxValue)] public int Page { get; init; } = 1;
    [Range(1, 100)] public int PageSize { get; init; } = 25;
    [EnumDataType(typeof(ProductStatus))] public ProductStatus? ProductStatus { get; init; }
    [EnumDataType(typeof(ProductModerationStatus))] public ProductModerationStatus? ModerationStatus { get; init; }
    [EnumDataType(typeof(SupplierApprovalStatus))] public SupplierApprovalStatus? SupplierStatus { get; init; }
    [Range(1, int.MaxValue)] public int? CategoryId { get; init; }
    [StringLength(100)] public string? Search { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new("The requested page offset exceeds the supported range.", [nameof(Page)]);
    }
}
public sealed record AdminProductModerationItem(int ProductId, string ProductName, int CategoryId,
    string CategoryName, decimal Price, int StockQuantity, string ProductStatus, string ModerationStatus,
    string? SuspensionReason, int PendingImageCount, int ApprovedImageCount, int RejectedImageCount,
    int SupplierId, string SupplierBusinessName, string SupplierApprovalStatus, bool SupplierAccountActive);
public sealed record AdminProductModerationPage(IReadOnlyList<AdminProductModerationItem> Items,
    int Page, int PageSize, int TotalCount, int TotalPages, bool HasPreviousPage, bool HasNextPage);
