namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum PublicProductImageRetrievalStatus
{
    Retrieved,
    NotFound,
    DatabaseUnavailable,
    StorageUnavailable,
    StoredContentInvalid,
    Failed
}

public sealed record PublicProductImageRetrievalResult(
    PublicProductImageRetrievalStatus Status,
    Stream? Content = null,
    string? ContentType = null);

public interface IPublicProductImageRetrievalService
{
    Task<PublicProductImageRetrievalResult> RetrieveAsync(
        int productId,
        int imageId,
        CancellationToken cancellationToken);
}
