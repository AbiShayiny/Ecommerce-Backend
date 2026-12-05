using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Category;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductImageUploadIntegrationTests
{
    [Fact]
    public async Task AnonymousJpegAndPngRetrievalUsesRelativeUrlsAndPreservesFiles()
    {
        var jpeg = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var png = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        fixture.ProductImageMalwareScanner.Reset(ProductImageMalwareVerdict.Unavailable);

        foreach (var (image, mediaType) in new[] { (jpeg, "image/jpeg"), (png, "image/png") })
        {
            var lastWriteUtc = File.GetLastWriteTimeUtc(image.FilePath);
            using (var request = new HttpRequestMessage(HttpMethod.Get, PublicImagePath(image.ProductId, image.ImageId)))
            {
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
                request.Headers.Host = "untrusted.example";
                using var response = await fixture.Client.SendAsync(request);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
                Assert.True(response.Headers.CacheControl?.NoStore);
                Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
                Assert.Equal("inline", response.Content.Headers.ContentDisposition?.DispositionType);
                Assert.Null(response.Content.Headers.ContentDisposition?.FileName);
                Assert.Equal(image.Bytes, await response.Content.ReadAsByteArrayAsync());
            }

            using (var request = new HttpRequestMessage(HttpMethod.Get, PublicImagePath(image.ProductId, image.ImageId)))
            {
                request.Headers.Range = new RangeHeaderValue(0, 3);
                request.Headers.TryAddWithoutValidation("If-None-Match", "*");
                using var response = await fixture.Client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(image.Bytes, await response.Content.ReadAsByteArrayAsync());
            }

            using (var detailRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/products/{image.ProductId}"))
            {
                detailRequest.Headers.Host = "untrusted.example";
                using var detailResponse = await fixture.Client.SendAsync(detailRequest);
                Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
                var detail = await detailResponse.Content.ReadFromJsonAsync<ProductDetailResponse>();
                Assert.NotNull(detail);
                var imageResponse = Assert.Single(detail.Images);
                Assert.Equal(image.ImageId, imageResponse.Id);
                Assert.Equal(PublicImagePath(image.ProductId, image.ImageId), imageResponse.ImageUrl);
                Assert.StartsWith("/api/", imageResponse.ImageUrl, StringComparison.Ordinal);
                Assert.True(imageResponse.IsCoverImage);
                Assert.Equal(0, imageResponse.DisplayOrder);
                Assert.DoesNotContain(fixture.ProductImageStorageRoot,
                    await detailResponse.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(image.StorageKey,
                    await detailResponse.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

                using var linkedResponse = await fixture.Client.GetAsync(imageResponse.ImageUrl);
                Assert.Equal(HttpStatusCode.OK, linkedResponse.StatusCode);
                Assert.Equal(mediaType, linkedResponse.Content.Headers.ContentType?.MediaType);
                Assert.Equal(image.Bytes, await linkedResponse.Content.ReadAsByteArrayAsync());
            }

            using (var admin = await GetPublicImageAsync(image, fixture.AdminAccessToken))
            {
                Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
                Assert.Equal(image.Bytes, await admin.Content.ReadAsByteArrayAsync());
            }

            var (buyerId, _) = await fixture.CreateUserAsync(UserRoles.Buyer);
            using (var buyer = await GetPublicImageAsync(image, fixture.IssueToken(buyerId, UserRoles.Buyer)))
            {
                Assert.Equal(HttpStatusCode.OK, buyer.StatusCode);
                Assert.Equal(image.Bytes, await buyer.Content.ReadAsByteArrayAsync());
            }

            using (var supplier = await GetPublicImageAsync(
                       image, fixture.IssueToken(image.SupplierUserId, UserRoles.Supplier)))
            {
                Assert.Equal(HttpStatusCode.OK, supplier.StatusCode);
                Assert.Equal(image.Bytes, await supplier.Content.ReadAsByteArrayAsync());
            }

            Assert.Equal(lastWriteUtc, File.GetLastWriteTimeUtc(image.FilePath));
            Assert.Equal(image.Bytes, await File.ReadAllBytesAsync(image.FilePath));
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var persisted = await db.Set<ProductImage>().AsNoTracking()
                    .SingleAsync(candidate => candidate.Id == image.ImageId);
                Assert.Equal(image.ProductId, persisted.ProductId);
                Assert.Equal(image.StorageKey, persisted.StorageKey);
                Assert.Equal(0, persisted.DisplayOrder);
                Assert.True(persisted.IsPrimary);
                Assert.Equal(ProductImageModerationStatus.Approved, persisted.ModerationStatus);
            }
        }

        Assert.Empty(fixture.ProductImageMalwareScanner.ScannedContents);

        var completedImage = jpeg;
        using (var exclusive = new FileStream(
                   completedImage.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(exclusive.CanRead);
        }
    }

    [Fact]
    public async Task MissingPendingRejectedHiddenAndMismatchedImagesSharePublicNotFoundBehavior()
    {
        var visible = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        var anotherVisible = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var pending = await AddStoredImageAsync(visible, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        var rejected = await AddStoredImageAsync(visible, SKEncodedImageFormat.Jpeg,
            ProductImageModerationStatus.Rejected);
        var draft = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png, lifecycle: ProductStatus.Draft);
        var deactivated = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png, lifecycle: ProductStatus.Deactivated);
        var suspended = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png, suspended: true);

        using (var publicDetail = await fixture.Client.GetAsync($"/api/products/{visible.ProductId}"))
        {
            Assert.Equal(HttpStatusCode.OK, publicDetail.StatusCode);
            var detail = await publicDetail.Content.ReadFromJsonAsync<ProductDetailResponse>();
            Assert.NotNull(detail);
            Assert.Equal(new[] { visible.ImageId }, detail.Images.Select(image => image.Id).ToArray());
            Assert.DoesNotContain(detail.Images, image => image.Id == pending.ImageId || image.Id == rejected.ImageId);
            Assert.Equal(PublicImagePath(visible.ProductId, visible.ImageId), Assert.Single(detail.Images).ImageUrl);
        }

        using (var hiddenDetail = await fixture.Client.GetAsync($"/api/products/{draft.ProductId}"))
            Assert.Equal(HttpStatusCode.NotFound, hiddenDetail.StatusCode);

        using (var lockedDraftFile = new FileStream(draft.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await AssertPublicNotFoundAsync(draft.ProductId, draft.ImageId);
            await AssertPublicNotFoundAsync(draft.ProductId, draft.ImageId, fixture.AdminAccessToken);
            await AssertPublicNotFoundAsync(draft.ProductId, draft.ImageId,
                fixture.IssueToken(draft.SupplierUserId, UserRoles.Supplier));
        }

        await AssertPublicNotFoundAsync(int.MaxValue, visible.ImageId);
        await AssertPublicNotFoundAsync(visible.ProductId, int.MaxValue);
        await AssertPublicNotFoundAsync(visible.ProductId, anotherVisible.ImageId);
        await AssertPublicNotFoundAsync(visible.ProductId, pending.ImageId);
        await AssertPublicNotFoundAsync(visible.ProductId, rejected.ImageId);
        await AssertPublicNotFoundAsync(deactivated.ProductId, deactivated.ImageId);
        await AssertPublicNotFoundAsync(suspended.ProductId, suspended.ImageId);

        using var response = await GetPublicImageAsync(visible, fixture.AdminAccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var fallback = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png, makePrimary: false);
        var fallbackSecond = await AddStoredImageAsync(fallback, SKEncodedImageFormat.Jpeg);
        using var fallbackDetailResponse = await fixture.Client.GetAsync($"/api/products/{fallback.ProductId}");
        var fallbackDetail = await fallbackDetailResponse.Content.ReadFromJsonAsync<ProductDetailResponse>();
        Assert.NotNull(fallbackDetail);
        Assert.Equal(fallback.ImageId,
            Assert.Single(fallbackDetail.Images, image => image.IsCoverImage).Id);
        Assert.Equal(new[] { fallback.ImageId, fallbackSecond.ImageId },
            fallbackDetail.Images.Select(image => image.Id).ToArray());
    }

    [Fact]
    public async Task PublicRetrievalEnforcesCategorySupplierApprovalAccountLockoutAndRoleRules()
    {
        var pendingSupplier = await CreateStoredProductImageAsync(
            SKEncodedImageFormat.Png, supplierApproval: SupplierApprovalStatus.Pending);
        var inactiveSupplier = await CreateStoredProductImageAsync(
            SKEncodedImageFormat.Png, supplierIsActive: false);
        var lockedSupplier = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var removedRoleSupplier = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        var hiddenCategory = await CreateInactiveCategoryAsync();
        var categoryProduct = await CreateStoredProductImageAsync(
            SKEncodedImageFormat.Png, categoryId: hiddenCategory);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(candidate => candidate.Id == lockedSupplier.SupplierUserId);
            user.LockoutEnabled = true;
            user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(5);
            await db.SaveChangesAsync();

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Ecommerce_Backend.Domain.Entities.Identity.ApplicationUser>>();
            var removedRoleUser = await userManager.FindByIdAsync(removedRoleSupplier.SupplierUserId.ToString("D"));
            Assert.NotNull(removedRoleUser);
            var removed = await userManager.RemoveFromRoleAsync(removedRoleUser!, UserRoles.Supplier);
            Assert.True(removed.Succeeded);
        }

        foreach (var hidden in new[] { pendingSupplier, inactiveSupplier, lockedSupplier, removedRoleSupplier, categoryProduct })
        {
            await AssertPublicNotFoundAsync(hidden.ProductId, hidden.ImageId);
            await AssertPublicNotFoundAsync(hidden.ProductId, hidden.ImageId, fixture.AdminAccessToken);
        }
    }

    [Fact]
    public async Task MissingMalformedCorruptedOversizedAndBusyFilesFailSafely()
    {
        var missing = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        File.Delete(missing.FilePath);
        await AssertPublicNotFoundAsync(missing.ProductId, missing.ImageId);

        var corrupted = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        await File.WriteAllBytesAsync(corrupted.FilePath, "<svg>synthetic</svg>"u8.ToArray());
        using (var invalid = await GetPublicImageAsync(corrupted))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, invalid.StatusCode);
            await AssertNoStorageDetailsAsync(invalid, corrupted);
        }

        using (var exclusive = new FileStream(
                   corrupted.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(exclusive.CanRead);
        }

        var oversized = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        await File.WriteAllBytesAsync(oversized.FilePath,
            new byte[PublicProductImageRetrievalService.MaximumPersistedImageBytes + 1]);
        using (var tooLarge = await GetPublicImageAsync(oversized))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, tooLarge.StatusCode);
            await AssertNoStorageDetailsAsync(tooLarge, oversized);
        }

        var malformedKey = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        var outsideSentinel = Path.Combine(fixture.ProductImageStorageRoot, "outside-image-sentinel.bin");
        await File.WriteAllTextAsync(outsideSentinel, "leave this synthetic sentinel unchanged");
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var entity = await db.Set<ProductImage>().SingleAsync(image => image.Id == malformedKey.ImageId);
            db.Entry(entity).Property(image => image.StorageKey).CurrentValue = "..\\outside-image-sentinel.bin";
            await db.SaveChangesAsync();
        }

        using (var badKey = await GetPublicImageAsync(malformedKey))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, badKey.StatusCode);
            await AssertNoStorageDetailsAsync(badKey, malformedKey);
        }

        Assert.Equal("leave this synthetic sentinel unchanged", await File.ReadAllTextAsync(outsideSentinel));

        var busy = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        using var locked = new FileStream(busy.FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        using var unavailable = await GetPublicImageAsync(busy);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        await AssertNoStorageDetailsAsync(unavailable, busy);
    }

    [Fact]
    public async Task OpenStreamsRemainBoundToImageIdentityAcrossDeleteReorderAndVisibilityRevocation()
    {
        var reorderImage = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        var second = await AddStoredImageAsync(reorderImage, SKEncodedImageFormat.Jpeg);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var imageService = scope.ServiceProvider.GetRequiredService<IPublicProductImageRetrievalService>();
            var opened = await imageService.RetrieveAsync(reorderImage.ProductId, reorderImage.ImageId, default);
            Assert.Equal(PublicProductImageRetrievalStatus.Retrieved, opened.Status);
            Assert.NotNull(opened.Content);
            await using var stream = opened.Content!;

            using var reorderRequest = new HttpRequestMessage(
                HttpMethod.Put, $"/api/supplier/products/{reorderImage.ProductId}/images/order")
            {
                Content = JsonContent.Create(new { imageIds = new[] { second.ImageId, reorderImage.ImageId } })
            };
            reorderRequest.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer", fixture.IssueToken(reorderImage.SupplierUserId, UserRoles.Supplier));
            using var reordered = await fixture.Client.SendAsync(reorderRequest);
            Assert.Equal(HttpStatusCode.OK, reordered.StatusCode);
            Assert.Equal(reorderImage.Bytes, await ReadAllAsync(stream));
        }

        using (var detailResponse = await fixture.Client.GetAsync($"/api/products/{reorderImage.ProductId}"))
        {
            var detail = await detailResponse.Content.ReadFromJsonAsync<ProductDetailResponse>();
            Assert.NotNull(detail);
            Assert.Equal(new[] { second.ImageId, reorderImage.ImageId },
                detail.Images.Select(image => image.Id).ToArray());
            Assert.True(detail.Images.Single(image => image.Id == reorderImage.ImageId).IsCoverImage);
            Assert.Equal(reorderImage.Bytes, await File.ReadAllBytesAsync(reorderImage.FilePath));
        }

        var deletionImage = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var deletionBackup = await AddStoredImageAsync(deletionImage, SKEncodedImageFormat.Png);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var imageService = scope.ServiceProvider.GetRequiredService<IPublicProductImageRetrievalService>();
            var opened = await imageService.RetrieveAsync(deletionImage.ProductId, deletionImage.ImageId, default);
            Assert.Equal(PublicProductImageRetrievalStatus.Retrieved, opened.Status);
            Assert.NotNull(opened.Content);
            await using var stream = opened.Content!;

            using var deleteRequest = new HttpRequestMessage(
                HttpMethod.Delete, $"/api/supplier/products/{deletionImage.ProductId}/images/{deletionImage.ImageId}");
            deleteRequest.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer", fixture.IssueToken(deletionImage.SupplierUserId, UserRoles.Supplier));
            using var deleted = await fixture.Client.SendAsync(deleteRequest);
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            Assert.Equal(deletionImage.Bytes, await ReadAllAsync(stream));
        }

        Assert.False(File.Exists(deletionImage.FilePath));
        await AssertPublicNotFoundAsync(deletionImage.ProductId, deletionImage.ImageId);
        using (var stillVisible = await GetPublicImageAsync(deletionBackup))
            Assert.Equal(HttpStatusCode.OK, stillVisible.StatusCode);

        var revoked = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var imageService = scope.ServiceProvider.GetRequiredService<IPublicProductImageRetrievalService>();
            var opened = await imageService.RetrieveAsync(revoked.ProductId, revoked.ImageId, default);
            Assert.Equal(PublicProductImageRetrievalStatus.Retrieved, opened.Status);
            Assert.NotNull(opened.Content);
            await using var stream = opened.Content!;

            await using (var mutationScope = fixture.Services.CreateAsyncScope())
            {
                var db = mutationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var product = await db.Set<ProductEntity>().Include(item => item.Images)
                    .SingleAsync(item => item.Id == revoked.ProductId);
                Assert.True(product.TrySuspend("Synthetic concurrent visibility revocation.", DateTime.UtcNow));
                await db.SaveChangesAsync();
            }

            await AssertPublicNotFoundAsync(revoked.ProductId, revoked.ImageId);
            Assert.Equal(revoked.Bytes, await ReadAllAsync(stream));
        }

        using var canceledScope = fixture.Services.CreateAsyncScope();
        var canceledService = canceledScope.ServiceProvider.GetRequiredService<IPublicProductImageRetrievalService>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => canceledService.RetrieveAsync(reorderImage.ProductId, reorderImage.ImageId, cancellation.Token));
    }

    private async Task<StoredProductImage> CreateStoredProductImageAsync(
        SKEncodedImageFormat format,
        SupplierApprovalStatus supplierApproval = SupplierApprovalStatus.Approved,
        bool supplierIsActive = true,
        ProductStatus lifecycle = ProductStatus.Published,
        bool suspended = false,
        bool makePrimary = true,
        int? categoryId = null)
    {
        var selectedCategoryId = categoryId ?? fixture.RegistrationCategoryId;
        var supplier = await fixture.CreateSupplierAsync(
            supplierApproval,
            isActive: supplierIsActive,
            categoryIds: [selectedCategoryId]);
        var bytes = CreateImage(format, 24, 20);
        var storage = fixture.Services.GetRequiredService<IProductImageStorage>();
        var key = storage.GenerateStorageKey();
        try
        {
            await using (var source = new MemoryStream(bytes, writable: false))
            {
                await storage.StageAsync(key, source, ProductImageContentValidator.MaximumEncodedBytes, default);
            }
            await storage.PromoteAsync(key, default);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var product = new ProductEntity
            {
                SupplierId = supplier.SupplierId,
                CategoryId = selectedCategoryId,
                Name = $"Synthetic public retrieval product {Guid.NewGuid():N}",
                Description = "Synthetic public Product Image retrieval test.",
                Price = 9.99m,
                StockQuantity = 4,
                WarrantyDurationMonths = 3,
                CreatedAt = DateTime.UtcNow
            };
            Assert.True(product.TryAddImage(new ProductImage(key)));
            db.Set<ProductEntity>().Add(product);
            await db.SaveChangesAsync();

            var image = Assert.Single(product.Images);
            Assert.True(product.TryApproveImage(image.Id));
            if (makePrimary)
            {
                Assert.True(product.TrySetPrimaryImage(image.Id));
            }
            if (lifecycle is ProductStatus.Published or ProductStatus.Deactivated)
            {
                Assert.True(product.TryPublish());
                if (lifecycle == ProductStatus.Deactivated)
                {
                    Assert.True(product.TryDeactivate());
                }
            }

            if (suspended)
            {
                Assert.True(product.TrySuspend("Synthetic hidden Product state.", DateTime.UtcNow));
            }

            await db.SaveChangesAsync();
            return new StoredProductImage(
                product.Id,
                image.Id,
                supplier.SupplierId,
                supplier.UserId,
                key,
                Path.Combine(fixture.ProductImageStorageRoot, "Images", key),
                bytes);
        }
        catch
        {
            Array.Clear(bytes);
            throw;
        }
    }

    private async Task<StoredProductImage> AddStoredImageAsync(
        StoredProductImage productImage,
        SKEncodedImageFormat format,
        ProductImageModerationStatus moderation = ProductImageModerationStatus.Approved)
    {
        var bytes = CreateImage(format, 22, 18);
        var storage = fixture.Services.GetRequiredService<IProductImageStorage>();
        var key = storage.GenerateStorageKey();
        try
        {
            await using (var source = new MemoryStream(bytes, writable: false))
            {
                await storage.StageAsync(key, source, ProductImageContentValidator.MaximumEncodedBytes, default);
            }
            await storage.PromoteAsync(key, default);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var product = await db.Set<ProductEntity>().Include(item => item.Images)
                .SingleAsync(item => item.Id == productImage.ProductId);
            Assert.True(product.TryAddImage(new ProductImage(key)));
            await db.SaveChangesAsync();
            var image = product.Images.Single(candidate => candidate.StorageKey == key);
            if (moderation == ProductImageModerationStatus.Approved)
            {
                Assert.True(product.TryApproveImage(image.Id));
            }
            else if (moderation == ProductImageModerationStatus.Rejected)
            {
                Assert.True(product.TryRejectImage(image.Id, "Synthetic rejected retrieval fixture."));
            }

            await db.SaveChangesAsync();
            return new StoredProductImage(
                productImage.ProductId,
                image.Id,
                productImage.SupplierId,
                productImage.SupplierUserId,
                key,
                Path.Combine(fixture.ProductImageStorageRoot, "Images", key),
                bytes);
        }
        catch
        {
            Array.Clear(bytes);
            throw;
        }
    }

    private async Task<int> CreateInactiveCategoryAsync()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var electronicsId = await db.Set<Category>().Where(category => category.Code == Category.ElectronicsCode)
            .Select(category => category.Id).SingleAsync();
        var category = new Category
        {
            Code = $"hidden-{Guid.NewGuid():N}"[..18],
            Name = $"Synthetic hidden category {Guid.NewGuid():N}",
            ParentId = electronicsId,
            IsActive = false
        };
        db.Set<Category>().Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private async Task<HttpResponseMessage> GetPublicImageAsync(StoredProductImage image, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, PublicImagePath(image.ProductId, image.ImageId));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task AssertPublicNotFoundAsync(int productId, int imageId, string? token = null)
    {
        using var response = await fixture.Client.SendAsync(CreateGetRequest(productId, imageId, token));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Product image not found.", body.RootElement.GetProperty("title").GetString());
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
    }

    private async Task AssertNoStorageDetailsAsync(HttpResponseMessage response, StoredProductImage image)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(image.StorageKey, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fixture.ProductImageStorageRoot, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stackTrace", body, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpRequestMessage CreateGetRequest(int productId, int imageId, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, PublicImagePath(productId, imageId));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static string PublicImagePath(int productId, int imageId) =>
        $"/api/products/{productId}/images/{imageId}";

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private sealed record StoredProductImage(
        int ProductId,
        int ImageId,
        int SupplierId,
        Guid SupplierUserId,
        string StorageKey,
        string FilePath,
        byte[] Bytes);
}
