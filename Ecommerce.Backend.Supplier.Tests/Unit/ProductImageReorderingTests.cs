using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Validators.Product;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ProductImageReorderingTests
{
    [Fact]
    public void EmptyImageCollectionAcceptsEmptyOrderOnly()
    {
        var product = CreateProduct();

        Assert.True(product.TryReorderImages(Array.Empty<int>()));
        Assert.False(product.TryReorderImages([1]));
        Assert.False(product.TryReorderImages(null));
    }

    [Fact]
    public void ReorderingPreservesIdsPrimaryModerationRejectionAndStorageKeys()
    {
        var product = CreateProduct(
            ProductImageModerationStatus.Approved,
            ProductImageModerationStatus.Pending,
            ProductImageModerationStatus.Rejected);
        var original = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
        Assert.True(product.TrySetPrimaryImage(original[0].Id));
        Assert.True(product.TryPublish());
        var before = original.ToDictionary(image => image.Id, image => (
            image.StorageKey, image.IsPrimary, image.ModerationStatus, image.RejectionReason));

        Assert.True(product.TryReorderImages([original[2].Id, original[0].Id, original[1].Id]));

        var ordered = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
        Assert.Equal(new[] { original[2].Id, original[0].Id, original[1].Id }, ordered.Select(image => image.Id));
        Assert.Equal(new[] { 0, 1, 2 }, ordered.Select(image => image.DisplayOrder));
        foreach (var image in ordered)
        {
            var previous = before[image.Id];
            Assert.Equal(previous.StorageKey, image.StorageKey);
            Assert.Equal(previous.IsPrimary, image.IsPrimary);
            Assert.Equal(previous.ModerationStatus, image.ModerationStatus);
            Assert.Equal(previous.RejectionReason, image.RejectionReason);
        }

        Assert.Equal(original[0].Id, product.GetPublicCoverImage()?.Id);
        Assert.Equal(ProductStatus.Published, product.Status);
    }

    [Fact]
    public void FirstApprovedFallbackFollowsNewOrderWhenThereIsNoApprovedPrimary()
    {
        var product = CreateProduct(
            ProductImageModerationStatus.Approved,
            ProductImageModerationStatus.Pending,
            ProductImageModerationStatus.Approved);
        var original = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
        Assert.True(product.TryPublish());
        Assert.True(product.TryReorderImages([original[1].Id, original[2].Id, original[0].Id]));

        Assert.Equal(original[2].Id, product.GetPublicCoverImage()?.Id);
    }

    [Fact]
    public async Task RequestValidatorAcceptsEmptyOnlyAsAContextualNoOpAndRejectsMalformedIdLists()
    {
        var validator = new ReorderProductImagesRequestValidator();

        Assert.True((await validator.ValidateAsync(new ReorderProductImagesRequest { ImageIds = [] })).IsValid);
        Assert.False((await validator.ValidateAsync(new ReorderProductImagesRequest { ImageIds = null })).IsValid);
        Assert.False((await validator.ValidateAsync(new ReorderProductImagesRequest { ImageIds = [1, 1] })).IsValid);
        Assert.False((await validator.ValidateAsync(new ReorderProductImagesRequest { ImageIds = [0] })).IsValid);
        Assert.False((await validator.ValidateAsync(new ReorderProductImagesRequest { ImageIds = [-1] })).IsValid);
        Assert.False((await validator.ValidateAsync(new ReorderProductImagesRequest
            { ImageIds = [1, 2, 3, 4, 5, 6] })).IsValid);
    }

    private static ProductEntity CreateProduct(params ProductImageModerationStatus[] states)
    {
        var product = new ProductEntity
        {
            Id = 1,
            SupplierId = 1,
            CategoryId = 1,
            Name = "Synthetic image reorder product",
            Description = "Product Image reorder domain test.",
            Price = 1m,
            StockQuantity = 1,
            WarrantyDurationMonths = 1,
            CreatedAt = DateTime.UtcNow
        };

        var nextId = 1;
        foreach (var state in states)
        {
            var image = new ProductImage($"{Guid.NewGuid():N}{Guid.NewGuid():N}");
            Assert.True(product.TryAddImage(image));
            typeof(ProductImage).GetProperty(nameof(ProductImage.Id))!.SetValue(image, nextId++);
        }

        var images = product.Images.ToArray();
        for (var index = 0; index < states.Length; index++)
        {
            if (states[index] == ProductImageModerationStatus.Approved)
            {
                Assert.True(product.TryApproveImage(images[index].Id));
            }
            else if (states[index] == ProductImageModerationStatus.Rejected)
            {
                Assert.True(product.TryRejectImage(images[index].Id, "Synthetic rejection reason."));
            }
        }

        return product;
    }
}
