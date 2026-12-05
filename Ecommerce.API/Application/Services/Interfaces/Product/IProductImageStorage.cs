namespace Ecommerce_Backend.Application.Services.Interfaces.Product;

public interface IProductImageStorage
{
    string GenerateStorageKey();

    void ValidateConfiguration();

    Task StageAsync(
        string storageKey,
        Stream source,
        long maximumBytes,
        CancellationToken cancellationToken);

    Task<Stream> OpenStagedReadAsync(string storageKey, CancellationToken cancellationToken);

    /// <summary>Opens an immutable final image for bounded public retrieval.</summary>
    Task<Stream> OpenFinalReadAsync(string storageKey, CancellationToken cancellationToken);

    Task PromoteAsync(string storageKey, CancellationToken cancellationToken);

    Task DeleteStagedAsync(string storageKey, CancellationToken cancellationToken);

    Task DeleteFinalAsync(string storageKey, CancellationToken cancellationToken);
}

public sealed class ProductImageStorageUnavailableException : IOException
{
    public ProductImageStorageUnavailableException() : base("Product Image storage is unavailable or not configured.")
    {
    }
}

public sealed class ProductImageStorageConflictException : IOException
{
    public ProductImageStorageConflictException() : base("Product Image storage key collision.")
    {
    }
}

public sealed class ProductImageEncodedSizeExceededException : IOException
{
    public ProductImageEncodedSizeExceededException() : base("Product Image exceeds the encoded-size limit.")
    {
    }
}

public sealed class ProductImageStorageCleanupException : IOException
{
    public ProductImageStorageCleanupException(Exception cause)
        : base("Product Image partial-file cleanup failed.", cause)
    {
    }
}

public sealed class ProductImageStorageIntegrityException : IOException
{
    public ProductImageStorageIntegrityException()
        : base("Product Image storage integrity validation failed.")
    {
    }
}
