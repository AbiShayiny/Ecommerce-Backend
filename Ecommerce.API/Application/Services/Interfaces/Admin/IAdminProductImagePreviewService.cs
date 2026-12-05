using Ecommerce_Backend.Application.Services.Interfaces.Auth;

namespace Ecommerce_Backend.Application.Services.Interfaces.Admin;

public enum AdminProductImagePreviewStatus
{
    Retrieved,
    Unauthorized,
    NotFound,
    DatabaseUnavailable,
    StorageUnavailable,
    StoredContentInvalid,
    Failed
}

public sealed record AdminProductImagePreviewResult(
    AdminProductImagePreviewStatus Status,
    Stream? Content = null,
    string? ContentType = null);

public interface IAdminProductImagePreviewService
{
    Task<AdminProductImagePreviewResult> RetrieveAsync(
        AuthenticatedJwtAccount admin,
        int productId,
        int imageId,
        CancellationToken cancellationToken);
}
