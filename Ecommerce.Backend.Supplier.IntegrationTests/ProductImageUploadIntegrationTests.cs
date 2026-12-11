using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

[Collection("Product Image SQL Integration")]
public sealed partial class ProductImageUploadIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task ApprovedSupplierUploadPersistsPendingImageAndReturnsSanitizedResponse()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var productId = await CreateProductAsync(supplier.SupplierId);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var requestBytes = CreateImage(SKEncodedImageFormat.Png, 40, 32);
        fixture.ProductImageMalwareScanner.Reset();
        try
        {
            using var response = await SendUploadAsync(
                productId, requestBytes, token, @"..\..\private\product.png", "image/png");

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Contains("private", response.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
            var json = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("storageKey", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(fixture.ProductImageStorageRoot, json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Location", string.Join(',', response.Headers.Select(header => header.Key)), StringComparison.OrdinalIgnoreCase);
            var dto = await response.Content.ReadFromJsonAsync<SupplierProductImageResponse>();
            Assert.NotNull(dto);
            Assert.Null(dto.ImageUrl);
            Assert.Equal(0, dto.DisplayOrder);
            Assert.False(dto.IsPrimary);
            Assert.Equal(ProductImageModerationStatus.Pending, dto.ModerationStatus);
            Assert.Null(dto.RejectionReason);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var image = await db.Set<ProductImage>().SingleAsync(candidate => candidate.ProductId == productId);
            Assert.Equal(dto.Id, image.Id);
            Assert.Equal(ProductImageModerationStatus.Pending, image.ModerationStatus);
            Assert.False(image.IsPrimary);
            Assert.Null(image.RejectionReason);
            Assert.Matches("^[0-9a-f]{64}$", image.StorageKey);

            var finalPath = Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey);
            Assert.True(File.Exists(finalPath));
            var finalBytes = await File.ReadAllBytesAsync(finalPath);
            var scans = fixture.ProductImageMalwareScanner.ScannedContents;
            Assert.Equal(2, scans.Count);
            Assert.Equal(requestBytes, scans[0]);
            Assert.Equal(finalBytes, scans[1]);
            Assert.Empty(Directory.GetFiles(Path.Combine(fixture.ProductImageStorageRoot, "Staging")));
            Array.Clear(finalBytes);
            foreach (var scanned in scans) Array.Clear(scanned);
        }
        finally
        {
            Array.Clear(requestBytes);
        }
    }

    [Fact]
    public async Task AuthorizationSessionRoleAndOwnershipAreCheckedWithoutRevealingProductExistence()
    {
        var owner = await CreateApprovedSupplierAsync();
        var otherSupplier = await CreateApprovedSupplierAsync();
        var ownProductId = await CreateProductAsync(owner.SupplierId);
        var otherProductId = await CreateProductAsync(otherSupplier.SupplierId);
        var bytes = CreateImage(SKEncodedImageFormat.Jpeg, 20, 18);
        try
        {
            using (var anonymous = await SendUploadAsync(ownProductId, bytes, null))
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            using (var invalid = await SendUploadAsync(ownProductId, bytes, "not-a-jwt"))
                Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);

            using (var expired = await SendUploadAsync(
                       ownProductId, bytes, fixture.IssueExpiredToken(owner.UserId, UserRoles.Supplier)))
                Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);

            var (buyerId, _) = await fixture.CreateUserAsync(UserRoles.Buyer);
            using (var buyer = await SendUploadAsync(ownProductId, bytes, fixture.IssueToken(buyerId, UserRoles.Buyer)))
                Assert.Equal(HttpStatusCode.Forbidden, buyer.StatusCode);

            using (var admin = await SendUploadAsync(ownProductId, bytes, fixture.AdminAccessToken))
                Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);

            using (var foreignProduct = await SendUploadAsync(otherProductId, bytes, fixture.IssueToken(owner.UserId, UserRoles.Supplier)))
                Assert.Equal(HttpStatusCode.NotFound, foreignProduct.StatusCode);

            using (var missingProduct = await SendUploadAsync(int.MaxValue, bytes, fixture.IssueToken(owner.UserId, UserRoles.Supplier)))
                Assert.Equal(HttpStatusCode.NotFound, missingProduct.StatusCode);

            var revokedToken = fixture.IssueToken(owner.UserId, UserRoles.Supplier);
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var session = await db.AuthSessions.Where(candidate => candidate.UserId == owner.UserId)
                    .OrderByDescending(candidate => candidate.CreatedAtUtc).FirstAsync();
                session.RevokedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            using (var revoked = await SendUploadAsync(ownProductId, bytes, revokedToken))
                Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

            var inactive = await CreateApprovedSupplierAsync();
            var inactiveProduct = await CreateProductAsync(inactive.SupplierId);
            var inactiveToken = fixture.IssueToken(inactive.UserId, UserRoles.Supplier);
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var user = await db.Users.SingleAsync(candidate => candidate.Id == inactive.UserId);
                user.IsActive = false;
                await db.SaveChangesAsync();
            }
            using (var inactiveResponse = await SendUploadAsync(inactiveProduct, bytes, inactiveToken))
                Assert.Equal(HttpStatusCode.Unauthorized, inactiveResponse.StatusCode);

            var pending = await fixture.CreateSupplierAsync(
                SupplierApprovalStatus.Pending,
                categoryIds: [fixture.RegistrationCategoryId]);
            var pendingProduct = await CreateProductAsync(pending.SupplierId);
            using (var pendingResponse = await SendUploadAsync(
                       pendingProduct, bytes, fixture.IssueToken(pending.UserId, UserRoles.Supplier)))
                Assert.Equal(HttpStatusCode.Unauthorized, pendingResponse.StatusCode);

            var roleRemoved = await CreateApprovedSupplierAsync();
            var roleRemovedProduct = await CreateProductAsync(roleRemoved.SupplierId);
            var roleRemovedToken = fixture.IssueToken(roleRemoved.UserId, UserRoles.Supplier);
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await userManager.FindByIdAsync(roleRemoved.UserId.ToString("D"));
                Assert.NotNull(user);
                var result = await userManager.RemoveFromRoleAsync(user!, UserRoles.Supplier);
                Assert.True(result.Succeeded);
            }
            using (var roleRemovedResponse = await SendUploadAsync(roleRemovedProduct, bytes, roleRemovedToken))
                Assert.Equal(HttpStatusCode.Unauthorized, roleRemovedResponse.StatusCode);

            await using var verifyScope = fixture.Services.CreateAsyncScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(await verifyDb.Set<ProductImage>().Where(image =>
                image.ProductId == ownProductId || image.ProductId == otherProductId || image.ProductId == inactiveProduct ||
                image.ProductId == pendingProduct || image.ProductId == roleRemovedProduct).ToListAsync());
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task MultipartShapeAndImageFailuresAreSanitizedAndFailClosed()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var productId = await CreateProductAsync(supplier.SupplierId);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var valid = CreateImage(SKEncodedImageFormat.Png, 22, 18);
        var excessiveDimension = CreateImage(SKEncodedImageFormat.Jpeg, 8_001, 1);
        var oversized = new byte[5 * 1024 * 1024 + 1];
        var finalFilesBefore = GetStoredImageFileNames();
        try
        {
            using (var missing = await SendFormAsync(productId, new MultipartFormDataContent(), token))
                Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

            using (var empty = await SendUploadAsync(productId, [], token))
                Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

            using (var multipleForm = new MultipartFormDataContent())
            {
                multipleForm.Add(CreateFile(valid, "file", "one.png", "image/png"));
                multipleForm.Add(CreateFile(valid, "file", "two.png", "image/png"));
                using var multiple = await SendFormAsync(productId, multipleForm, token);
                Assert.Equal(HttpStatusCode.BadRequest, multiple.StatusCode);
            }

            using (var unexpectedForm = new MultipartFormDataContent())
            {
                unexpectedForm.Add(new StringContent("unexpected"), "extra");
                using var unexpected = await SendFormAsync(productId, unexpectedForm, token);
                Assert.Equal(HttpStatusCode.BadRequest, unexpected.StatusCode);
            }

            using (var wrongContentType = new HttpRequestMessage(HttpMethod.Post, UploadPath(productId))
                   { Content = JsonContent.Create(new { file = "not multipart" }) })
            {
                wrongContentType.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await fixture.Client.SendAsync(wrongContentType);
                Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
            }

            using (var unsupported = await SendUploadAsync(productId, valid, token, "image.gif", "image/gif"))
                Assert.Equal(HttpStatusCode.UnsupportedMediaType, unsupported.StatusCode);

            using (var mismatch = await SendUploadAsync(productId, valid, token, "image.png", "image/jpeg"))
                Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);

            using (var corrupt = await SendUploadAsync(productId, [1, 2, 3, 4, 5], token, "image.jpg", "image/jpeg"))
                Assert.Equal(HttpStatusCode.BadRequest, corrupt.StatusCode);

            using (var excessivePixels = await SendUploadAsync(productId, excessiveDimension, token, "large.jpg", "image/jpeg"))
                Assert.Equal(HttpStatusCode.BadRequest, excessivePixels.StatusCode);

            using (var overEncodedLimit = await SendUploadAsync(productId, oversized, token, "large.jpg", "image/jpeg"))
                Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overEncodedLimit.StatusCode);

            fixture.ProductImageMalwareScanner.Reset(ProductImageMalwareVerdict.Malicious);
            using (var malicious = await SendUploadAsync(productId, valid, token))
                Assert.Equal(HttpStatusCode.BadRequest, malicious.StatusCode);

            fixture.ProductImageMalwareScanner.Reset(ProductImageMalwareVerdict.Unavailable);
            using (var unavailable = await SendUploadAsync(productId, valid, token))
                Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);

            fixture.ProductImageMalwareScanner.Reset(ProductImageMalwareVerdict.Inconclusive);
            using (var inconclusive = await SendUploadAsync(productId, valid, token))
                Assert.Equal(HttpStatusCode.ServiceUnavailable, inconclusive.StatusCode);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(await db.Set<ProductImage>().Where(image => image.ProductId == productId).ToListAsync());
            Assert.Equal(finalFilesBefore, GetStoredImageFileNames());
            var stagedFiles = Directory.GetFiles(Path.Combine(fixture.ProductImageStorageRoot, "Staging"));
            Assert.True(stagedFiles.Length == 0,
                $"Unexpected staged entries: {string.Join(",", stagedFiles.Select(Path.GetFileName))}");
        }
        finally
        {
            Array.Clear(valid);
            Array.Clear(excessiveDimension);
            Array.Clear(oversized);
            fixture.ProductImageMalwareScanner.Reset();
        }
    }

    [Fact]
    public async Task LifecycleRulesAndPublicImageProjectionRemainUnchanged()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var publishedId = await CreateProductAsync(supplier.SupplierId, lifecycle: ProductStatus.Published);
        var deactivatedId = await CreateProductAsync(supplier.SupplierId, lifecycle: ProductStatus.Deactivated);
        var suspendedId = await CreateProductAsync(supplier.SupplierId, suspended: true);
        var bytes = CreateImage(SKEncodedImageFormat.Jpeg, 24, 24);
        try
        {
            foreach (var productId in new[] { publishedId, deactivatedId })
            {
                using var response = await SendUploadAsync(productId, bytes, token, "photo.jpg", "image/jpeg");
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            }

            using (var suspendedResponse = await SendUploadAsync(suspendedId, bytes, token, "photo.jpg", "image/jpeg"))
                Assert.Equal(HttpStatusCode.Conflict, suspendedResponse.StatusCode);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var published = await db.Set<ProductEntity>().Include(product => product.Images)
                .SingleAsync(product => product.Id == publishedId);
            var deactivated = await db.Set<ProductEntity>().Include(product => product.Images)
                .SingleAsync(product => product.Id == deactivatedId);
            var suspended = await db.Set<ProductEntity>().SingleAsync(product => product.Id == suspendedId);
            Assert.Equal(ProductStatus.Published, published.Status);
            Assert.Equal(ProductStatus.Deactivated, deactivated.Status);
            Assert.Equal(ProductModerationStatus.Suspended, suspended.ModerationStatus);
            Assert.Single(published.Images, image => image.ModerationStatus == ProductImageModerationStatus.Approved);
            var pending = Assert.Single(published.Images, image => image.ModerationStatus == ProductImageModerationStatus.Pending);
            var publicImages = ProductImageMapper.MapPublicImages(published);
            Assert.Single(publicImages);
            Assert.DoesNotContain(publicImages, publicImage => publicImage.Id == pending.Id);
            Assert.Single(deactivated.Images, image => image.ModerationStatus == ProductImageModerationStatus.Pending);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task ConcurrentUploadsUseProductLockAndCannotExceedFiveImages()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var productId = await CreateProductAsync(supplier.SupplierId, existingImageCount: 4);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var bytes = CreateImage(SKEncodedImageFormat.Png, 18, 16);
        fixture.ProductImageMalwareScanner.Reset();
        var barrier = fixture.ProductImageMalwareScanner.PauseNextScans(2);
        try
        {
            var first = SendUploadAsync(productId, bytes, token);
            var second = SendUploadAsync(productId, bytes, token);
            await barrier.Reached.WaitAsync(TimeSpan.FromSeconds(20));
            barrier.Resume();
            using var firstResponse = await first;
            using var secondResponse = await second;

            Assert.Equal(1, new[] { firstResponse.StatusCode, secondResponse.StatusCode }
                .Count(status => status == HttpStatusCode.Created));
            Assert.Equal(1, new[] { firstResponse.StatusCode, secondResponse.StatusCode }
                .Count(status => status == HttpStatusCode.Conflict));

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var images = await db.Set<ProductImage>().Where(image => image.ProductId == productId)
                .OrderBy(image => image.DisplayOrder).ToListAsync();
            Assert.Equal(5, images.Count);
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, images.Select(image => image.DisplayOrder));
            Assert.Equal(5, images.Select(image => image.StorageKey).Distinct(StringComparer.Ordinal).Count());

            using var sixth = await SendUploadAsync(productId, bytes, token);
            Assert.Equal(HttpStatusCode.Conflict, sixth.StatusCode);
            Assert.Equal(5, await db.Set<ProductImage>().CountAsync(image => image.ProductId == productId));
        }
        finally
        {
            barrier.Resume();
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task EligibilityChangeDuringScanIsRejectedBeforePersistence()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var productId = await CreateProductAsync(supplier.SupplierId);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var bytes = CreateImage(SKEncodedImageFormat.Png, 20, 20);
        var finalFilesBefore = GetStoredImageFileNames();
        fixture.ProductImageMalwareScanner.Reset();
        var pause = fixture.ProductImageMalwareScanner.PauseNextScan();
        try
        {
            var pendingResponse = SendUploadAsync(productId, bytes, token);
            await pause.Reached.WaitAsync(TimeSpan.FromSeconds(20));
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var user = await db.Users.SingleAsync(candidate => candidate.Id == supplier.UserId);
                user.IsActive = false;
                await db.SaveChangesAsync();
            }

            pause.Resume();
            using var response = await pendingResponse;
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            await using var verifyScope = fixture.Services.CreateAsyncScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(await verifyDb.Set<ProductImage>().Where(image => image.ProductId == productId).ToListAsync());
            Assert.Equal(finalFilesBefore, GetStoredImageFileNames());
            Assert.Empty(Directory.GetFiles(Path.Combine(fixture.ProductImageStorageRoot, "Staging")));
        }
        finally
        {
            pause.Resume();
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task ConfirmedDatabaseFailureRollsBackImageAndCompensatesPromotedFile()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var productId = await CreateProductAsync(supplier.SupplierId);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var bytes = CreateImage(SKEncodedImageFormat.Png, 20, 20);
        using (var firstResponse = await SendUploadAsync(productId, bytes, token))
            Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        var finalFilesBefore = GetStoredImageFileNames();
        var failureCountBefore = fixture.CommandInterceptor.ProductImageFailureCount;
        fixture.ProductImageMalwareScanner.Reset();
        fixture.CommandInterceptor.FailAfterProductImageInsert();
        try
        {
            using var response = await SendUploadAsync(productId, bytes, token);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(failureCountBefore + 1, fixture.CommandInterceptor.ProductImageFailureCount);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var persistedImages = await db.Set<ProductImage>().Where(image => image.ProductId == productId).ToListAsync();
            Assert.Single(persistedImages);
            Assert.True(File.Exists(Path.Combine(
                fixture.ProductImageStorageRoot, "Images", persistedImages[0].StorageKey)));
            Assert.Equal(finalFilesBefore, GetStoredImageFileNames());
            Assert.Empty(Directory.GetFiles(Path.Combine(fixture.ProductImageStorageRoot, "Staging")));
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task AmbiguousCommitIsVerifiedInAnIndependentScopeAndPreservesReferencedFile()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var productId = await CreateProductAsync(supplier.SupplierId);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var bytes = CreateImage(SKEncodedImageFormat.Png, 20, 20);
        fixture.ProductImageMalwareScanner.Reset();
        var failureCountBefore = fixture.ProductImageCommitInterceptor.FailureCount;
        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        try
        {
            using var response = await SendUploadAsync(productId, bytes, token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(failureCountBefore + 1, fixture.ProductImageCommitInterceptor.FailureCount);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var image = await db.Set<ProductImage>().SingleAsync(candidate => candidate.ProductId == productId);
            var finalPath = Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey);
            Assert.True(File.Exists(finalPath));
            Assert.Equal(ProductImageModerationStatus.Pending, image.ModerationStatus);
            var finalBytes = await File.ReadAllBytesAsync(finalPath);
            var scans = fixture.ProductImageMalwareScanner.ScannedContents;
            Assert.Equal(2, scans.Count);
            Assert.Equal(finalBytes, scans[1]);
            Assert.Empty(Directory.GetFiles(Path.Combine(fixture.ProductImageStorageRoot, "Staging")));
            Array.Clear(finalBytes);
            foreach (var scanned in scans) Array.Clear(scanned);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task DefinitiveRollbackAfterCommitAttemptCleansOnlyTheFailedUploadFile()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var productId = await CreateProductAsync(supplier.SupplierId);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var bytes = CreateImage(SKEncodedImageFormat.Png, 20, 20);
        using (var firstResponse = await SendUploadAsync(productId, bytes, token))
            Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        var finalFilesBefore = GetStoredImageFileNames();
        fixture.ProductImageMalwareScanner.Reset();
        fixture.ProductImageCommitInterceptor.FailBeforeCommit();
        try
        {
            using var response = await SendUploadAsync(productId, bytes, token);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var images = await db.Set<ProductImage>().Where(image => image.ProductId == productId).ToListAsync();
            Assert.Single(images);
            Assert.Equal(finalFilesBefore, GetStoredImageFileNames());
            Assert.True(File.Exists(Path.Combine(
                fixture.ProductImageStorageRoot, "Images", images[0].StorageKey)));
            Assert.Empty(Directory.GetFiles(Path.Combine(fixture.ProductImageStorageRoot, "Staging")));
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    private Task<TestSupplierAccount> CreateApprovedSupplierAsync() => fixture.CreateSupplierAsync(
        SupplierApprovalStatus.Approved,
        categoryIds: [fixture.RegistrationCategoryId]);

    private async Task<int> CreateProductAsync(
        int supplierId,
        int existingImageCount = 0,
        ProductStatus lifecycle = ProductStatus.Draft,
        bool suspended = false)
    {
        if (lifecycle is ProductStatus.Published or ProductStatus.Deactivated)
        {
            existingImageCount = Math.Max(1, existingImageCount);
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new ProductEntity
        {
            SupplierId = supplierId,
            CategoryId = fixture.RegistrationCategoryId,
            Name = $"Synthetic image test product {Guid.NewGuid():N}",
            Description = "Synthetic Product Image upload fixture.",
            Price = 12.34m,
            StockQuantity = 10,
            WarrantyDurationMonths = 12,
            CreatedAt = DateTime.UtcNow
        };
        for (var index = 0; index < existingImageCount; index++)
        {
            Assert.True(product.TryAddImage(new ProductImage($"synthetic-existing-{Guid.NewGuid():N}")));
        }

        if (suspended)
        {
            Assert.True(product.TrySuspend("Synthetic integration suspension.", DateTime.UtcNow));
        }

        db.Set<ProductEntity>().Add(product);
        await db.SaveChangesAsync();

        if (existingImageCount >= 4)
        {
            var seededImages = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
            Assert.True(product.TryApproveImage(seededImages[0].Id));
            Assert.True(product.TryRejectImage(seededImages[1].Id, "Synthetic preexisting rejection."));
            await db.SaveChangesAsync();
        }

        if (lifecycle is ProductStatus.Published or ProductStatus.Deactivated)
        {
            var firstImage = Assert.Single(product.Images, image => image.DisplayOrder == 0);
            Assert.True(product.TryApproveImage(firstImage.Id));
            Assert.True(product.TryPublish());
            if (lifecycle == ProductStatus.Deactivated)
            {
                Assert.True(product.TryDeactivate());
            }
            await db.SaveChangesAsync();
        }

        return product.Id;
    }

    private async Task<HttpResponseMessage> SendUploadAsync(
        int productId,
        byte[] bytes,
        string? bearerToken,
        string filename = "product.png",
        string mediaType = "image/png",
        string field = "file")
    {
        var form = new MultipartFormDataContent();
        form.Add(CreateFile(bytes, field, filename, mediaType));
        return await SendFormAsync(productId, form, bearerToken);
    }

    private async Task<HttpResponseMessage> SendFormAsync(
        int productId, HttpContent form, string? bearerToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, UploadPath(productId)) { Content = form };
        if (bearerToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        return await fixture.Client.SendAsync(request);
    }

    private static ByteArrayContent CreateFile(byte[] bytes, string field, string filename, string mediaType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        // MultipartFormDataContent owns and disposes the file part.
        content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
        {
            Name = $"\"{field}\"",
            FileName = $"\"{filename}\""
        };
        return content;
    }

    private static string UploadPath(int productId) => $"/api/supplier/products/{productId}/images";

    private string[] GetStoredImageFileNames()
    {
        var directory = Path.Combine(fixture.ProductImageStorageRoot, "Images");
        return Directory.Exists(directory)
            ? Directory.GetFiles(directory).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal).ToArray()
            : [];
    }

    private static byte[] CreateImage(SKEncodedImageFormat format, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(new SKColor(60, 100, 140));
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }
}
