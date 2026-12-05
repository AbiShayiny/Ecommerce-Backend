using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ProductImageDeletionDomainTests
{
    [Fact]
    public void DraftProductMayRemoveItsOnlyImage()
    {
        var product = CreateProduct(ProductImageModerationStatus.Pending);
        var image = Assert.Single(product.Images);

        Assert.True(product.TryRemoveImage(image.Id, out var removed));
        Assert.Same(image, removed);
        Assert.Empty(product.Images);
    }

    [Fact]
    public void PublishedProductCannotRemoveItsLastApprovedImage()
    {
        var product = CreateProduct(ProductImageModerationStatus.Approved);
        Assert.True(product.TryPublish());
        var approved = Assert.Single(product.Images);

        Assert.False(product.TryRemoveImage(approved.Id, out var removed));
        Assert.Null(removed);
        Assert.Same(approved, Assert.Single(product.Images));
    }

    [Fact]
    public void SuspendedProductCannotRemoveImages()
    {
        var product = CreateProduct(ProductImageModerationStatus.Pending);
        var image = Assert.Single(product.Images);
        Assert.True(product.TrySuspend("Synthetic suspension.", DateTime.UtcNow));

        Assert.False(product.TryRemoveImage(image.Id, out var removed));
        Assert.Null(removed);
        Assert.Same(image, Assert.Single(product.Images));
    }

    [Fact]
    public void RemovingPrimaryDoesNotPromoteAnotherAndCompactsDisplayOrder()
    {
        var product = CreateProduct(
            ProductImageModerationStatus.Approved,
            ProductImageModerationStatus.Pending,
            ProductImageModerationStatus.Approved);
        var original = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
        Assert.True(product.TrySetPrimaryImage(original[0].Id));
        Assert.True(product.TryPublish());

        Assert.True(product.TryRemoveImage(original[0].Id, out _));

        var remaining = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
        Assert.Equal(new[] { 0, 1 }, remaining.Select(image => image.DisplayOrder));
        Assert.All(remaining, image => Assert.False(image.IsPrimary));
        Assert.Equal(original[2].Id, product.GetPublicCoverImage()?.Id);
        Assert.Equal(ProductStatus.Published, product.Status);
    }

    private static ProductEntity CreateProduct(params ProductImageModerationStatus[] states)
    {
        var product = new ProductEntity
        {
            Id = 1,
            SupplierId = 1,
            CategoryId = 1,
            Name = "Synthetic image deletion product",
            Description = "Product Image domain test.",
            Price = 1m,
            StockQuantity = 1,
            WarrantyDurationMonths = 1,
            CreatedAt = DateTime.UtcNow
        };
        var nextImageId = 1;
        foreach (var state in states)
        {
            var image = new ProductImage($"{Guid.NewGuid():N}{Guid.NewGuid():N}");
            Assert.True(product.TryAddImage(image));
            typeof(ProductImage).GetProperty(nameof(ProductImage.Id))!.SetValue(image, nextImageId++);
        }

        var images = product.Images.ToArray();
        for (var index = 0; index < states.Length; index++)
        {
            if (states[index] == ProductImageModerationStatus.Approved)
                Assert.True(product.TryApproveImage(images[index].Id));
            else if (states[index] == ProductImageModerationStatus.Rejected)
                Assert.True(product.TryRejectImage(images[index].Id, "Synthetic rejection."));
        }

        return product;
    }
}
