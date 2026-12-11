using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageReorderingStatus
{
    Reordered,
    InvalidRequest,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    DatabaseUnavailable
}

public sealed record ProductImageReorderingResult(
    ProductImageReorderingStatus Status,
    IReadOnlyList<SupplierProductImageResponse>? Images = null);

public interface IProductImageReorderingService
{
    Task<ProductImageReorderingResult> ReorderAsync(
        int productId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        ReorderProductImagesRequest request,
        CancellationToken cancellationToken);
}
