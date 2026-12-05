namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageContentReadStatus
{
    Retrieved,
    NotFound,
    StorageUnavailable,
    StoredContentInvalid,
    Failed
}

public sealed record ProductImageContentReadResult(
    ProductImageContentReadStatus Status,
    Stream? Content = null,
    string? ContentType = null);

public interface IProductImageContentReader
{
    Task<ProductImageContentReadResult> ReadAsync(
        string storageKey,
        CancellationToken cancellationToken);
}
