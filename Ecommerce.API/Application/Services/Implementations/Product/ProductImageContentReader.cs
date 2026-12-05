using Ecommerce_Backend.Application.Services.Interfaces.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

public sealed class ProductImageContentReader(
    IProductImageStorage storage,
    ILogger<ProductImageContentReader> logger) : IProductImageContentReader
{
    public const int MaximumPersistedImageBytes = 5 * 1024 * 1024;

    private static ReadOnlySpan<byte> JpegSignature => [0xff, 0xd8, 0xff];
    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];

    public async Task<ProductImageContentReadResult> ReadAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var stream = await storage.OpenFinalReadAsync(storageKey, cancellationToken);
            try
            {
                var contentType = await ValidateAndRewindAsync(stream, cancellationToken);
                return new(ProductImageContentReadStatus.Retrieved, stream, contentType);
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
            return new(ProductImageContentReadStatus.NotFound);
        }
        catch (DirectoryNotFoundException failure)
        {
            LogStorageUnavailable(failure);
            return new(ProductImageContentReadStatus.StorageUnavailable);
        }
        catch (ProductImageStorageUnavailableException failure)
        {
            LogStorageUnavailable(failure);
            return new(ProductImageContentReadStatus.StorageUnavailable);
        }
        catch (UnauthorizedAccessException failure)
        {
            LogStorageUnavailable(failure);
            return new(ProductImageContentReadStatus.StorageUnavailable);
        }
        catch (Exception failure) when (
            failure is ProductImageStorageIntegrityException or InvalidDataException or ArgumentException)
        {
            logger.LogError(
                "Product Image stored-content validation failed. Failure type {FailureType}.",
                failure.GetType().Name);
            return new(ProductImageContentReadStatus.StoredContentInvalid);
        }
        catch (IOException failure) when (IsTemporaryStorageFailure(failure))
        {
            LogStorageUnavailable(failure);
            return new(ProductImageContentReadStatus.StorageUnavailable);
        }
        catch (Exception failure)
        {
            logger.LogError(
                "Product Image content retrieval failed. Failure type {FailureType}.",
                failure.GetType().Name);
            return new(ProductImageContentReadStatus.Failed);
        }
    }

    private static async Task<string> ValidateAndRewindAsync(
        Stream stream,
        CancellationToken cancellationToken)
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

    private void LogStorageUnavailable(Exception failure) => logger.LogWarning(
        "Product Image storage is temporarily unavailable. Failure type {FailureType}.",
        failure.GetType().Name);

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
