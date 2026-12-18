using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Validators.Product;
using Ecommerce_Backend.Controllers.Admin;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Microsoft.AspNetCore.Authorization;
using FluentValidation.TestHelper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ProductImageTests
{
    [Fact]
    public void ProductImagesCanBeReorderedAndRemovedThroughDomainRules()
    {
        var product = NewProduct();
        var first = NewImage();
        var second = NewImage();
        Assert.True(product.TryAddImage(first));
        SetId(first, 1);
        Assert.True(product.TryAddImage(second));
        SetId(second, 2);
        Assert.Equal(new[] { 0, 1 }, product.Images.Select(image => image.DisplayOrder));

        Assert.True(product.TryReorderImages(new[] { second.Id, first.Id }));
        Assert.Equal(0, second.DisplayOrder);
        Assert.Equal(1, first.DisplayOrder);
        Assert.True(product.TryRemoveImage(second.Id, out var removed));
        Assert.Same(second, removed);
        Assert.Equal(0, first.DisplayOrder);
    }

    [Fact]
    public void PublishedProductCannotLoseItsLastApprovedImage()
    {
        var product = NewProduct();
        var image = NewImage();
        Assert.True(product.TryAddImage(image));
        SetId(image, 1);
        Assert.True(product.TryApproveImage(image.Id));
        Assert.True(product.TryPublish());
        Assert.False(product.TryRemoveImage(image.Id, out _));
    }

    [Fact]
    public void ImageModerationAllowsPendingToApprovedOrRejectedOnly()
    {
        var approvedProduct = NewProduct();
        var approvedImage = NewImage();
        Assert.True(approvedProduct.TryAddImage(approvedImage));
        SetId(approvedImage, 1);
        Assert.True(approvedProduct.TryApproveImage(approvedImage.Id));
        Assert.False(approvedProduct.TryRejectImage(approvedImage.Id, "Changed after approval"));

        var rejectedProduct = NewProduct();
        var rejectedImage = NewImage();
        Assert.True(rejectedProduct.TryAddImage(rejectedImage));
        SetId(rejectedImage, 2);
        Assert.True(rejectedProduct.TryRejectImage(rejectedImage.Id, "Unsupported content"));
        Assert.False(rejectedProduct.TryApproveImage(rejectedImage.Id));
    }

    [Fact]
    public void AdminImageModerationValidatorRequiresReasonOnlyForRejection()
    {
        var validator = new AdminProductImageModerationRequestValidator();

        Assert.True(validator.TestValidate(new AdminProductImageModerationRequest
        {
            ModerationStatus = "Approved"
        }).IsValid);
        Assert.True(validator.TestValidate(new AdminProductImageModerationRequest
        {
            ModerationStatus = "Rejected",
            RejectionReason = "Unclear image"
        }).IsValid);
        Assert.False(validator.TestValidate(new AdminProductImageModerationRequest
        {
            ModerationStatus = "Rejected"
        }).IsValid);
        Assert.False(validator.TestValidate(new AdminProductImageModerationRequest
        {
            ModerationStatus = "Approved",
            RejectionReason = "Unexpected reason"
        }).IsValid);
    }

    [Fact]
    public void AdminImageModerationControllerIsAdminOnlyAndExposesRequiredRoutes()
    {
        var authorization = Assert.Single(typeof(AdminProductImagesController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>());
        Assert.Equal(UserRoles.Admin, authorization.Roles);

        var routes = typeof(AdminProductImagesController)
            .GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>()
            .Select(route => route.Template).ToArray();
        Assert.Contains("api/admin/product-images", routes);
        Assert.Contains("api/admin/products/images", routes);
    }

    [Fact]
    public void UploadValidatorRejectsUnsupportedFormatAndOversizedFiles()
    {
        var validator = new UploadProductImageRequestValidator();
        var unsupported = new UploadProductImageRequest { File = FormFile("photo.gif", 10) };
        var oversized = new UploadProductImageRequest { File = FormFile("photo.png", 5L * 1024 * 1024 + 1) };

        Assert.False(validator.TestValidate(unsupported).IsValid);
        Assert.False(validator.TestValidate(oversized).IsValid);
    }

    private static Product NewProduct() => new()
    {
        SupplierId = 10,
        CategoryId = 20,
        Name = "Test product",
        Description = "Test description",
        Price = 100,
        StockQuantity = 1,
        WarrantyDurationMonths = 12,
        CreatedAt = DateTime.UtcNow
    };

    private static ProductImage NewImage()
    {
        return new ProductImage(Guid.NewGuid().ToString("N"));
    }

    private static void SetId(ProductImage image, int id) =>
        typeof(ProductImage).GetProperty(nameof(ProductImage.Id))!.SetValue(image, id);

    private static IFormFile FormFile(string name, long length)
    {
        var stream = new MemoryStream(new byte[Math.Min(length, 1)]);
        return new FormFile(stream, 0, length, "file", name);
    }
}
