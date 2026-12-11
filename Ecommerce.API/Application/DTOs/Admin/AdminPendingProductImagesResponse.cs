namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminPendingProductImagesResponse(
    IReadOnlyList<AdminPendingProductImageResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    bool HasPreviousPage,
    bool HasNextPage);

public sealed record AdminPendingProductImageResponse(
    int ImageId,
    int ProductId,
    string ProductName,
    int SupplierId,
    string SupplierBusinessName,
    string ModerationStatus,
    int DisplayOrder,
    bool IsPrimary,
    string ProductStatus,
    string ProductModerationStatus,
    string SupplierApprovalStatus,
    bool SupplierAccountActive,
    bool CategoryActive)
{
    public string PreviewUrl => $"/api/admin/products/{ProductId}/images/{ImageId}";
}
