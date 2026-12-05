using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

public sealed class PublicProductImageRetrievalService(
    IProductRepository products,
    ICategoryService categories,
    IProductImageStorage storage,
    ILogger<PublicProductImageRetrievalService> logger) : IPublicProductImageRetrievalService
{
    public const int MaximumPersistedImageBytes = 5 * 1024 * 1024;

    private static ReadOnlySpan<byte> JpegSignature => [0xff, 0xd8, 0xff];
    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];

    public async Task<PublicProductImageRetrievalResult> RetrieveAsync(
        int productId,
        int imageId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (productId <= 0 || imageId <= 0)
        {
            return new(PublicProductImageRetrievalStatus.NotFound);
        }

        try
        {
            var eligibleCategories = await categories.ListPublicAsync(cancellationToken);
            var storageKey = await products.GetPublicImageStorageKeyAsync(
                productId,
                imageId,
                eligibleCategories.Select(category => category.Id).ToArray(),
                cancellationToken);
            if (storageKey is null)
            {
                return new(PublicProductImageRetrievalStatus.NotFound);
            }

            var stream = await storage.OpenFinalReadAsync(storageKey, cancellationToken);
            try
            {
                var contentType = await ValidateAndRewindAsync(stream, cancellationToken);
                return new(PublicProductImageRetrievalStatus.Retrieved, stream, contentType);
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (FileNotFoundException)
        {
            logger.LogWarning(
                "An eligible Product image file is missing for Product {ProductId} and image {ImageId}.",
                productId,
                imageId);
            return new(PublicProductImageRetrievalStatus.NotFound);
        }
        catch (DirectoryNotFoundException)
        {
            logger.LogWarning(
                "Product Image storage directories are unavailable for Product {ProductId} and image {ImageId}.",
                productId,
                imageId);
            return new(PublicProductImageRetrievalStatus.StorageUnavailable);
        }
        catch (ProductImageStorageUnavailableException)
        {
            logger.LogWarning(
                "Product Image storage is unavailable for Product {ProductId} and image {ImageId}.",
                productId,
                imageId);
            return new(PublicProductImageRetrievalStatus.StorageUnavailable);
        }
        catch (UnauthorizedAccessException)
        {
            logger.LogWarning(
                "Product Image storage access was denied for Product {ProductId} and image {ImageId}.",
                productId,
                imageId);
            return new(PublicProductImageRetrievalStatus.StorageUnavailable);
        }
        catch (Exception failure) when (
            failure is ProductImageStorageIntegrityException or InvalidDataException or ArgumentException)
        {
            logger.LogError(
                "Stored Product image integrity validation failed for Product {ProductId} and image {ImageId}.",
                productId,
                imageId);
            return new(PublicProductImageRetrievalStatus.StoredContentInvalid);
        }
        catch (Exception failure) when (IsDatabaseUnavailable(failure))
        {
            logger.LogWarning(
                "Product image authorization data is temporarily unavailable for Product {ProductId} and image {ImageId}.",
                productId,
                imageId);
            return new(PublicProductImageRetrievalStatus.DatabaseUnavailable);
        }
        catch (IOException failure) when (IsTemporaryStorageFailure(failure))
        {
            logger.LogWarning(
                "Product Image storage is temporarily unavailable for Product {ProductId} and image {ImageId}. Failure type {FailureType}.",
                productId,
                imageId,
                failure.GetType().Name);
            return new(PublicProductImageRetrievalStatus.StorageUnavailable);
        }
        catch (Exception failure)
        {
            logger.LogError(
                "Product image retrieval failed for Product {ProductId} and image {ImageId}. Failure type {FailureType}.",
                productId,
                imageId,
                failure.GetType().Name);
            return new(PublicProductImageRetrievalStatus.Failed);
        }
    }

    private static async Task<string> ValidateAndRewindAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (!stream.CanRead || !stream.CanSeek || stream.Length is < 8 or > MaximumPersistedImageBytes)
        {
            throw new ProductImageStorageIntegrityException();
        }

        var signature = new byte[8];
        try
        {
            var count = 0;
            while (count < signature.Length)
            {
                var read = await stream.ReadAsync(signature.AsMemory(count), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                count += read;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var contentType = IdentifyContentType(signature, count);

            if (contentType is null)
            {
                throw new ProductImageStorageIntegrityException();
            }

            stream.Position = 0;
            return contentType;
        }
        finally
        {
            Array.Clear(signature);
        }
    }

    private static string? IdentifyContentType(byte[] signature, int count) =>
        count >= JpegSignature.Length && signature.AsSpan(0, JpegSignature.Length).SequenceEqual(JpegSignature)
            ? "image/jpeg"
            : count == PngSignature.Length && signature.AsSpan().SequenceEqual(PngSignature)
                ? "image/png"
                : null;

    private static bool IsDatabaseUnavailable(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (SqlServerAvailability.IsUnavailable(current))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTemporaryStorageFailure(IOException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is UnauthorizedAccessException)
            {
                return true;
            }

            if (current is IOException io && (io.HResult & 0xffff) is 21 or 23 or 32 or 33 or 53 or 64 or 112 or 121)
            {
                return true;
            }
        }

        return false;
    }
}
