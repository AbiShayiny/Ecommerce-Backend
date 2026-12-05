namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public enum ProductImageContentValidationStatus
{
    Valid,
    UnsupportedFormat,
    InvalidImage,
    EncodedSizeExceeded,
    DecodedSizeExceeded,
    ProcessingUnavailable
}

public sealed record ProductImageContentValidationResult(
    ProductImageContentValidationStatus Status,
    byte[]? NormalizedBytes = null,
    string? DetectedContentType = null)
{
    public static ProductImageContentValidationResult Invalid(ProductImageContentValidationStatus status) => new(status);
}

public interface IProductImageContentValidator
{
    Task<ProductImageContentValidationResult> NormalizeAsync(
        Stream source,
        string extension,
        string declaredContentType,
        CancellationToken cancellationToken);
}
