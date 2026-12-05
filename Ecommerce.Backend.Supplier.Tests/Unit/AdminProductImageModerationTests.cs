using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Validators.Admin;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AdminProductImageModerationTests
{
    [Fact]
    public async Task RequestValidatorAcceptsOnlyValidApprovalAndRejectionShapes()
    {
        var validator = new AdminProductImageModerationRequestValidator();
        Assert.True((await validator.ValidateAsync(new AdminProductImageModerationRequest { ModerationStatus = "Approved" })).IsValid);
        Assert.True((await validator.ValidateAsync(new AdminProductImageModerationRequest
        {
            ModerationStatus = "Rejected",
            RejectionReason = "  valid reason  "
        })).IsValid);

        Assert.False((await validator.ValidateAsync(new AdminProductImageModerationRequest { ModerationStatus = null })).IsValid);
        Assert.False((await validator.ValidateAsync(new AdminProductImageModerationRequest { ModerationStatus = "Pending" })).IsValid);
        Assert.False((await validator.ValidateAsync(new AdminProductImageModerationRequest { ModerationStatus = "0" })).IsValid);
        Assert.False((await validator.ValidateAsync(new AdminProductImageModerationRequest
        {
            ModerationStatus = "Rejected",
            RejectionReason = " \t "
        })).IsValid);
        Assert.False((await validator.ValidateAsync(new AdminProductImageModerationRequest
        {
            ModerationStatus = "Rejected",
            RejectionReason = new string('x', ProductImage.MaximumRejectionReasonLength + 1)
        })).IsValid);
        Assert.False((await validator.ValidateAsync(new AdminProductImageModerationRequest
        {
            ModerationStatus = "Approved",
            RejectionReason = "contradictory"
        })).IsValid);
    }

    [Fact]
    public void ApprovalAndRejectionUseTheAggregateTransitionRules()
    {
        var product = CreateProduct(ProductImageModerationStatus.Pending,
            ProductImageModerationStatus.Approved,
            ProductImageModerationStatus.Rejected);
        var images = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
        Assert.True(product.TrySetPrimaryImage(images[1].Id));

        Assert.True(product.TryApproveImage(images[0].Id));
        Assert.Equal(ProductImageModerationStatus.Approved, images[0].ModerationStatus);
        Assert.True(product.TryRejectImage(images[1].Id, "  replacement reason  "));
        Assert.Equal(ProductImageModerationStatus.Rejected, images[1].ModerationStatus);
        Assert.Equal("replacement reason", images[1].RejectionReason);
        Assert.False(images[1].IsPrimary);

        Assert.True(product.TryApproveImage(images[2].Id));
        Assert.Equal(ProductImageModerationStatus.Approved, images[2].ModerationStatus);
        Assert.Null(images[2].RejectionReason);
        Assert.False(product.TryRejectImage(images[2].Id, new string('x', ProductImage.MaximumRejectionReasonLength + 1)));
    }

    [Fact]
    public void PublishedProductCannotLoseItsLastApprovedImageAndFallbackIsPreserved()
    {
        var product = CreateProduct(ProductImageModerationStatus.Approved,
            ProductImageModerationStatus.Approved,
            ProductImageModerationStatus.Pending);
        var images = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
        Assert.True(product.TrySetPrimaryImage(images[0].Id));
        Assert.True(product.TryPublish());

        Assert.True(product.TryRejectImage(images[0].Id, "remove primary"));
        Assert.False(images[0].IsPrimary);
        Assert.Equal(images[1].Id, product.GetPublicCoverImage()?.Id);
        Assert.False(product.TryRejectImage(images[1].Id, "would remove final approved"));
        Assert.Equal(ProductImageModerationStatus.Approved, images[1].ModerationStatus);
        Assert.Equal(ProductStatus.Published, product.Status);
    }

    [Fact]
    public void RejectedImageCannotChangeItsReasonWithoutAReapprovalTransition()
    {
        var product = CreateProduct(ProductImageModerationStatus.Rejected);
        var rejected = Assert.Single(product.Images);

        Assert.True(product.TryRejectImage(rejected.Id, "Synthetic rejection reason."));
        Assert.False(product.TryRejectImage(rejected.Id, "different reason"));
        Assert.Equal("Synthetic rejection reason.", rejected.RejectionReason);
    }

    private static ProductEntity CreateProduct(params ProductImageModerationStatus[] states)
    {
        var product = new ProductEntity
        {
            Id = 1,
            SupplierId = 1,
            CategoryId = 1,
            Name = "Synthetic image moderation product",
            Description = "Product Image moderation domain test.",
            Price = 1m,
            StockQuantity = 1,
            WarrantyDurationMonths = 1,
            CreatedAt = DateTime.UtcNow
        };

        var id = 1;
        foreach (var state in states)
        {
            var image = new ProductImage($"{Guid.NewGuid():N}{Guid.NewGuid():N}");
            Assert.True(product.TryAddImage(image));
            typeof(ProductImage).GetProperty(nameof(ProductImage.Id))!.SetValue(image, id++);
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
