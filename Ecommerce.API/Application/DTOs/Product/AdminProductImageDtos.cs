using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.DTOs.Product;

public sealed class AdminProductImageListQuery
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    public ProductImageModerationStatus? Status { get; init; }
    public int? ProductId { get; init; }
    public string? Search { get; init; }
}

public sealed class AdminProductImagePageResponse
{
    public IReadOnlyList<AdminProductImageResponse> Items { get; init; } = Array.Empty<AdminProductImageResponse>();
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages { get; init; }
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page < TotalPages;
}

public sealed class AdminProductImageResponse
{
    public int ImageId { get; init; }
    public int ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public int SupplierId { get; init; }
    public string SupplierBusinessName { get; init; } = string.Empty;
    public string ModerationStatus { get; init; } = string.Empty;
    public string? RejectionReason { get; init; }
    public int DisplayOrder { get; init; }
    public bool IsPrimary { get; init; }
    public string ProductStatus { get; init; } = string.Empty;
    public string ProductModerationStatus { get; init; } = string.Empty;
    public string SupplierApprovalStatus { get; init; } = string.Empty;
    public bool SupplierAccountActive { get; init; }
    public bool CategoryActive { get; init; }
    public string PreviewUrl { get; init; } = string.Empty;
}

public sealed class AdminProductImageModerationRequest
{
    public string? ModerationStatus { get; init; }
    public string? RejectionReason { get; init; }
}

public sealed class AdminProductImageModerationResponse
{
    public int ProductId { get; init; }
    public int ImageId { get; init; }
    public string ModerationStatus { get; init; } = string.Empty;
    public string? RejectionReason { get; init; }
    public int DisplayOrder { get; init; }
    public bool IsPrimary { get; init; }
    public string PreviewUrl { get; init; } = string.Empty;
}

public sealed class ProductImageModerationHistoryResponse
{
    public Guid Id { get; init; }
    public int ImageId { get; init; }
    public Guid AdminUserId { get; init; }
    public string PreviousStatus { get; init; } = string.Empty;
    public string NewStatus { get; init; } = string.Empty;
    public string? Reason { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
}
