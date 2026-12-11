using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageUploadStatus
{
    Created,
    InvalidRequest,
    UnsupportedFormat,
    TooLarge,
    InvalidImage,
    MaliciousContent,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    ScannerUnavailable,
    ImageProcessingUnavailable,
    StorageUnavailable,
    DatabaseUnavailable,
    PersistenceOutcomeUnknown
}

public sealed record ProductImageUploadResult(
    ProductImageUploadStatus Status,
    SupplierProductImageResponse? Image = null,
    string? ConflictCode = null);

public interface IProductImageUploadService
{
    Task<ProductImageUploadResult> CheckAccessAsync(
        int productId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken);

    Task<ProductImageUploadResult> UploadAsync(
        int productId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        UploadProductImageRequest request,
        CancellationToken cancellationToken);
}
