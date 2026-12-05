using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

public sealed class PublicProductImageRetrievalService(
    IProductRepository products,
    ICategoryService categories,
    IProductImageContentReader contentReader,
    ILogger<PublicProductImageRetrievalService> logger) : IPublicProductImageRetrievalService
{
    public const int MaximumPersistedImageBytes = ProductImageContentReader.MaximumPersistedImageBytes;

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

            var content = await contentReader.ReadAsync(storageKey, cancellationToken);
            return content.Status switch
            {
                ProductImageContentReadStatus.Retrieved => new(
                    PublicProductImageRetrievalStatus.Retrieved, content.Content, content.ContentType),
                ProductImageContentReadStatus.NotFound => new(PublicProductImageRetrievalStatus.NotFound),
                ProductImageContentReadStatus.StorageUnavailable => new(PublicProductImageRetrievalStatus.StorageUnavailable),
                ProductImageContentReadStatus.StoredContentInvalid => new(PublicProductImageRetrievalStatus.StoredContentInvalid),
                ProductImageContentReadStatus.Failed => new(PublicProductImageRetrievalStatus.Failed),
                _ => new(PublicProductImageRetrievalStatus.Failed)
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure) when (IsDatabaseUnavailable(failure))
        {
            logger.LogWarning(
                "Product image authorization data is temporarily unavailable for Product {ProductId} and image {ImageId}.",
                productId,
                imageId);
            return new(PublicProductImageRetrievalStatus.DatabaseUnavailable);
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

}
