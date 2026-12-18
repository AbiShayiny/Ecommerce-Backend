using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageModerationMutationStatus
{
    Updated,
    NotFound,
    InvalidTransition
}

public sealed record ProductImageModerationMutationResult(
    ProductImageModerationMutationStatus Status,
    AdminProductImageModerationResponse? Image = null);

public enum ProductImageModerationReadStatus
{
    Found,
    NotFound
}

public sealed record ProductImageModerationReadResult(
    ProductImageModerationReadStatus Status,
    string? StorageKey = null);

public interface IProductImageModerationService
{
    Task<AdminProductImagePageResponse> ListAsync(
        AdminProductImageListQuery query, CancellationToken cancellationToken);

    Task<ProductImageModerationReadResult> GetPreviewAsync(
        int imageId, int? productId, CancellationToken cancellationToken);

    Task<ProductImageModerationMutationResult> ModerateAsync(
        int imageId, int? productId, Guid adminUserId,
        ProductImageModerationStatus status, string? rejectionReason,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ProductImageModerationHistoryResponse>?> GetHistoryAsync(
        int imageId, CancellationToken cancellationToken);
}
