using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageUploadStatus
{
    Uploaded,
    Forbidden,
    NotFound,
    LimitReached,
    InvalidFile
}

public sealed record ProductImageUploadResult(
    ProductImageUploadStatus Status, SupplierProductImageResponse? Image = null);

public enum ProductImageMutationStatus
{
    Updated,
    Forbidden,
    NotFound,
    InvalidOperation
}

public sealed record ProductImageMutationResult(
    ProductImageMutationStatus Status, IReadOnlyList<SupplierProductImageResponse>? Images = null);

public enum ProductImageReadStatus
{
    Found,
    Forbidden,
    NotFound
}

public sealed record ProductImageReadResult(
    ProductImageReadStatus Status, string? StorageKey = null);

public interface IProductImageService
{
    Task<ProductImageUploadResult> UploadImageAsync(
        int productId, AuthenticatedJwtAccount account, UploadProductImageRequest request,
        CancellationToken cancellationToken);

    Task<ProductImageMutationResult> DeleteImageAsync(
        int productId, int imageId, AuthenticatedJwtAccount account, CancellationToken cancellationToken);

    Task<ProductImageMutationResult> ReorderImagesAsync(
        int productId, ReorderProductImagesRequest request, AuthenticatedJwtAccount account,
        CancellationToken cancellationToken);

    Task<ProductImageReadResult> GetOwnedImageAsync(
        int productId, int imageId, AuthenticatedJwtAccount account, CancellationToken cancellationToken);

    Task<ProductImageReadResult> GetPublicImageAsync(
        int productId, int imageId, CancellationToken cancellationToken);
}
