using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductImageUploadIntegrationTests
{
    [Fact]
    public async Task AdminModerationSupportsTransitionsPublicFallbackAndPrivatePreview()
    {
        var product = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var pending = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        var rejected = await AddStoredImageAsync(product, SKEncodedImageFormat.Jpeg,
            ProductImageModerationStatus.Rejected);
        var pendingOriginalBytes = await File.ReadAllBytesAsync(pending.FilePath);
        var rejectedOriginalBytes = await File.ReadAllBytesAsync(rejected.FilePath);
        try
        {
            using (var publicPending = await GetPublicImageAsync(pending))
                Assert.Equal(HttpStatusCode.NotFound, publicPending.StatusCode);
            using (var previewPending = await GetAdminPreviewAsync(
                       pending.ProductId, pending.ImageId, fixture.AdminAccessToken))
                Assert.Equal(HttpStatusCode.OK, previewPending.StatusCode);

            using (var approved = await SendModerationAsync(
                       pending.ProductId, pending.ImageId, new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            {
                Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
                Assert.True(approved.Headers.CacheControl?.NoStore);
                var response = await approved.Content.ReadFromJsonAsync<AdminProductImageModerationResponse>();
                Assert.NotNull(response);
                Assert.Equal(pending.ProductId, response.ProductId);
                Assert.Equal(pending.ImageId, response.ImageId);
                Assert.Equal("Approved", response.ModerationStatus);
                Assert.Null(response.RejectionReason);
                Assert.Equal($"/api/admin/products/{pending.ProductId}/images/{pending.ImageId}", response.PreviewUrl);
                var json = await approved.Content.ReadAsStringAsync();
                Assert.DoesNotContain(pending.StorageKey, json, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(fixture.ProductImageStorageRoot, json, StringComparison.OrdinalIgnoreCase);
            }

            using (var publicApproved = await GetPublicImageAsync(pending))
            {
                Assert.Equal(HttpStatusCode.OK, publicApproved.StatusCode);
                Assert.Equal(pendingOriginalBytes, await publicApproved.Content.ReadAsByteArrayAsync());
            }
            await AssertNotQueuedAsync(pending.ImageId);

            using (var repeatedApproval = await SendModerationAsync(
                       pending.ProductId, pending.ImageId, new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
                Assert.Equal(HttpStatusCode.OK, repeatedApproval.StatusCode);

            using (var repeatReject = await SendModerationAsync(
                       rejected.ProductId, rejected.ImageId,
                       new { moderationStatus = "Rejected", rejectionReason = "  Synthetic rejected retrieval fixture.  " },
                       fixture.AdminAccessToken))
                Assert.Equal(HttpStatusCode.OK, repeatReject.StatusCode);

            using (var approveRejected = await SendModerationAsync(
                       rejected.ProductId, rejected.ImageId,
                       new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            {
                Assert.Equal(HttpStatusCode.OK, approveRejected.StatusCode);
                var dto = await approveRejected.Content.ReadFromJsonAsync<AdminProductImageModerationResponse>();
                Assert.NotNull(dto);
                Assert.Null(dto.RejectionReason);
            }

            using (var rejectPrimary = await SendModerationAsync(
                       product.ProductId, product.ImageId,
                       new { moderationStatus = "Rejected", rejectionReason = "  no longer representative  " },
                       fixture.AdminAccessToken))
            {
                Assert.Equal(HttpStatusCode.OK, rejectPrimary.StatusCode);
                var dto = await rejectPrimary.Content.ReadFromJsonAsync<AdminProductImageModerationResponse>();
                Assert.NotNull(dto);
                Assert.Equal("Rejected", dto.ModerationStatus);
                Assert.Equal("no longer representative", dto.RejectionReason);
                Assert.False(dto.IsPrimary);
            }

            using (var publicRejected = await GetPublicImageAsync(product))
                Assert.Equal(HttpStatusCode.NotFound, publicRejected.StatusCode);
            using (var fallback = await GetPublicImageAsync(pending))
                Assert.Equal(HttpStatusCode.OK, fallback.StatusCode);
            using (var rejectedPreview = await GetAdminPreviewAsync(
                       product.ProductId, product.ImageId, fixture.AdminAccessToken))
                Assert.Equal(HttpStatusCode.OK, rejectedPreview.StatusCode);
            await AssertNotQueuedAsync(product.ImageId);

            using (var details = await fixture.Client.GetAsync($"/api/products/{product.ProductId}"))
            {
                Assert.Equal(HttpStatusCode.OK, details.StatusCode);
                var response = await details.Content.ReadFromJsonAsync<ProductDetailResponse>();
                Assert.NotNull(response);
                Assert.Contains(response.Images, image => image.Id == pending.ImageId && image.IsCoverImage);
                Assert.DoesNotContain(response.Images, image => image.Id == product.ImageId);
            }

            using (var changedReason = await SendModerationAsync(
                       product.ProductId, product.ImageId,
                       new { moderationStatus = "Rejected", rejectionReason = "different reason" },
                       fixture.AdminAccessToken))
                Assert.Equal(HttpStatusCode.Conflict, changedReason.StatusCode);

            using (var publicFinalApproved = await GetPublicImageAsync(rejected))
                Assert.Equal(HttpStatusCode.OK, publicFinalApproved.StatusCode);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var imageRows = await db.Set<ProductImage>().Where(item => item.ProductId == product.ProductId)
                .OrderBy(item => item.DisplayOrder).ToListAsync();
            Assert.Equal(new[] { 0, 1, 2 }, imageRows.Select(item => item.DisplayOrder));
            Assert.Equal(new[] { product.StorageKey, pending.StorageKey, rejected.StorageKey },
                imageRows.Select(item => item.StorageKey));
            Assert.Equal(ProductImageModerationStatus.Rejected,
                imageRows.Single(item => item.Id == product.ImageId).ModerationStatus);
            Assert.Equal("no longer representative",
                imageRows.Single(item => item.Id == product.ImageId).RejectionReason);
            Assert.Equal(pendingOriginalBytes, await File.ReadAllBytesAsync(pending.FilePath));
            Assert.Equal(rejectedOriginalBytes, await File.ReadAllBytesAsync(rejected.FilePath));
            using var exclusive = new FileStream(
                pending.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        finally
        {
            Array.Clear(pendingOriginalBytes);
            Array.Clear(rejectedOriginalBytes);
        }
    }

    [Fact]
    public async Task AdminModerationRejectsInvalidOverpostedAndUnauthorizedRequestsWithoutMutation()
    {
        var product = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var image = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        var (buyerId, _) = await fixture.CreateUserAsync(UserRoles.Buyer);
        var invalid = new object[]
        {
            new { moderationStatus = "Pending" },
            new { moderationStatus = "0" },
            new { moderationStatus = (string?)null },
            new { moderationStatus = "Rejected" },
            new { moderationStatus = "Rejected", rejectionReason = "  " },
            new { moderationStatus = "Rejected", rejectionReason = new string('x', 1001) },
            new { moderationStatus = "Approved", rejectionReason = "contradiction" },
            new { moderationStatus = "Approved", storageKey = image.StorageKey }
        };

        foreach (var payload in invalid)
        {
            using var response = await SendModerationAsync(
                image.ProductId, image.ImageId, payload, fixture.AdminAccessToken);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }

        using (var numeric = await SendModerationRawAsync(
                   image.ProductId, image.ImageId, "{\"moderationStatus\":2}", "application/json", fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.BadRequest, numeric.StatusCode);
        using (var malformed = await SendModerationRawAsync(
                   image.ProductId, image.ImageId, "{", "application/json", fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        using (var wrongType = await SendModerationRawAsync(
                   image.ProductId, image.ImageId, "{}", "text/plain", fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);
        using (var anonymous = await SendModerationRawAsync(
                   image.ProductId, image.ImageId, "{}", "application/json", null))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var buyer = await SendModerationRawAsync(
                   image.ProductId, image.ImageId, "{}", "application/json",
                   fixture.IssueToken(buyerId, UserRoles.Buyer)))
            Assert.Equal(HttpStatusCode.Forbidden, buyer.StatusCode);

        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var current = await verifyDb.Set<ProductImage>().SingleAsync(item => item.Id == image.ImageId);
        Assert.Equal(ProductImageModerationStatus.Pending, current.ModerationStatus);
        Assert.Null(current.RejectionReason);
    }

    [Fact]
    public async Task AdminModerationRequiresValidStoredContentForApprovalButCanRejectMissingFile()
    {
        var baseImage = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var pending = await AddStoredImageAsync(baseImage, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        File.Delete(pending.FilePath);

        using (var approval = await SendModerationAsync(
                   pending.ProductId, pending.ImageId, new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.Conflict, approval.StatusCode);

        using (var rejection = await SendModerationAsync(
                   pending.ProductId, pending.ImageId,
                   new { moderationStatus = "Rejected", rejectionReason = "missing persisted content" },
                   fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.OK, rejection.StatusCode);

        Assert.False(File.Exists(pending.FilePath));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var current = await db.Set<ProductImage>().SingleAsync(item => item.Id == pending.ImageId);
        Assert.Equal(ProductImageModerationStatus.Rejected, current.ModerationStatus);
        Assert.Equal("missing persisted content", current.RejectionReason);
    }

    [Fact]
    public async Task AdminApprovalRejectsUnsafeCorruptOversizedAndUnavailableStoredContent()
    {
        var product = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var unsafeKey = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [dbo].[ProductImage] SET [StorageKey] = {"../outside.png"} WHERE [Id] = {unsafeKey.ImageId}
                """);
        }

        using (var response = await SendModerationAsync(
                   unsafeKey.ProductId, unsafeKey.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await AssertNoStorageDetailsAsync(response, unsafeKey);
        }

        var corrupt = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        await File.WriteAllBytesAsync(corrupt.FilePath, [1, 2, 3, 4, 5, 6, 7, 8]);
        using (var response = await SendModerationAsync(
                   corrupt.ProductId, corrupt.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, await File.ReadAllBytesAsync(corrupt.FilePath));

        var oversized = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        await File.WriteAllBytesAsync(oversized.FilePath,
            new byte[ProductImageContentReader.MaximumPersistedImageBytes + 1]);
        using (var response = await SendModerationAsync(
                   oversized.ProductId, oversized.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var unavailable = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        await using (var exclusive = new FileStream(
                         unavailable.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (var response = await SendModerationAsync(
                   unavailable.ProductId, unavailable.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            await AssertNoStorageDetailsAsync(response, unavailable);
        }

        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        foreach (var image in new[] { unsafeKey, corrupt, oversized, unavailable })
        {
            Assert.Equal(ProductImageModerationStatus.Pending,
                (await verifyDb.Set<ProductImage>().SingleAsync(row => row.Id == image.ImageId)).ModerationStatus);
        }
    }

    [Fact]
    public async Task AdminMayModerateSuspendedProductsWithIneligibleSupplierAndCategory()
    {
        var inactiveCategory = await CreateInactiveCategoryAsync();
        var ineligibleProduct = await CreateStoredProductImageAsync(
            SKEncodedImageFormat.Jpeg,
            supplierApproval: SupplierApprovalStatus.Pending,
            supplierIsActive: false,
            lifecycle: ProductStatus.Draft,
            suspended: true,
            categoryId: inactiveCategory);
        var pending = await AddStoredImageAsync(ineligibleProduct, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);

        using (var response = await SendModerationAsync(
                   pending.ProductId, pending.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await db.Set<ProductEntity>().SingleAsync(item => item.Id == pending.ProductId);
        var supplier = await db.Set<SupplierEntity>().SingleAsync(item => item.Id == pending.SupplierId);
        var account = await db.Users.SingleAsync(item => item.Id == pending.SupplierUserId);
        var category = await db.Set<Ecommerce_Backend.Domain.Entities.Category.Category>()
            .SingleAsync(item => item.Id == inactiveCategory);
        Assert.Equal(ProductStatus.Draft, product.Status);
        Assert.Equal(ProductModerationStatus.Suspended, product.ModerationStatus);
        Assert.Equal(SupplierApprovalStatus.Pending, supplier.ApprovalStatus);
        Assert.False(account.IsActive);
        Assert.False(category.IsActive);
    }

    [Fact]
    public async Task AdminAuthorizationChangesAreRejectedBeforePrivateStorageAccess()
    {
        var product = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var pending = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);

        var expired = await fixture.CreateUserAsync(UserRoles.Admin);
        var expiredToken = fixture.IssueExpiredToken(expired.UserId, UserRoles.Admin);
        var revoked = await fixture.CreateUserAsync(UserRoles.Admin);
        var revokedToken = fixture.IssueToken(revoked.UserId, UserRoles.Admin);
        await RevokeLatestSessionAsync(revoked.UserId);
        var inactive = await fixture.CreateUserAsync(UserRoles.Admin);
        var inactiveToken = fixture.IssueToken(inactive.UserId, UserRoles.Admin);
        await SetAdminActiveAsync(inactive.UserId, false);
        var stale = await fixture.CreateUserAsync(UserRoles.Admin);
        var staleToken = fixture.IssueToken(stale.UserId, UserRoles.Admin);
        await IncrementAdminTokenVersionAsync(stale.UserId);
        var removedRole = await fixture.CreateUserAsync(UserRoles.Admin);
        var removedRoleToken = fixture.IssueToken(removedRole.UserId, UserRoles.Admin);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(removedRole.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True((await userManager.RemoveFromRoleAsync(user!, UserRoles.Admin)).Succeeded);
        }

        var denied = new[]
        {
            expiredToken, revokedToken, inactiveToken, staleToken, removedRoleToken
        };
        await using var exclusive = new FileStream(
            pending.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        foreach (var token in denied)
        {
            using var response = await SendModerationAsync(
                pending.ProductId, pending.ImageId, new { moderationStatus = "Approved" }, token);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using (var authorizedButStorageLocked = await SendModerationAsync(
                   pending.ProductId, pending.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, authorizedButStorageLocked.StatusCode);

        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(ProductImageModerationStatus.Pending,
            (await verifyDb.Set<ProductImage>().SingleAsync(image => image.Id == pending.ImageId)).ModerationStatus);
    }

    [Fact]
    public async Task AdminRoleRemovalBetweenInitialCheckAndMutationTransactionPreventsPersistence()
    {
        var product = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var pending = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var adminToken = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var pause = fixture.CommandInterceptor.PauseNextAdminProductImageModerationAuthorizationCheck();
        try
        {
            var operation = SendModerationAsync(
                pending.ProductId, pending.ImageId,
                new { moderationStatus = "Approved" }, adminToken);
            await pause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await userManager.FindByIdAsync(admin.UserId.ToString("D"));
                Assert.NotNull(user);
                Assert.True((await userManager.RemoveFromRoleAsync(user!, UserRoles.Admin)).Succeeded);
            }

            pause.Release.TrySetResult();
            using var response = await operation;
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            pause.Release.TrySetResult();
        }

        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(ProductImageModerationStatus.Pending,
            (await verifyDb.Set<ProductImage>().SingleAsync(image => image.Id == pending.ImageId)).ModerationStatus);
    }

    [Fact]
    public async Task ConcurrentAdminRejectionsCannotRemoveEveryApprovedImageFromPublishedProduct()
    {
        var first = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var second = await AddStoredImageAsync(first, SKEncodedImageFormat.Png);
        var requests = await Task.WhenAll(
            SendModerationAsync(first.ProductId, first.ImageId,
                new { moderationStatus = "Rejected", rejectionReason = "first reviewed" }, fixture.AdminAccessToken),
            SendModerationAsync(second.ProductId, second.ImageId,
                new { moderationStatus = "Rejected", rejectionReason = "second reviewed" }, fixture.AdminAccessToken));
        using var firstResponse = requests[0];
        using var secondResponse = requests[1];

        Assert.Equal(1, requests.Count(response => response.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, requests.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await db.Set<Ecommerce_Backend.Domain.Entities.Product.Product>()
            .Include(item => item.Images).SingleAsync(item => item.Id == first.ProductId);
        Assert.Equal(ProductStatus.Published, product.Status);
        Assert.Single(product.Images, item => item.ModerationStatus == ProductImageModerationStatus.Approved);
    }

    [Fact]
    public async Task ModerationCommitFailureIsVerifiedOrReturnsUnknownWithoutFalseSuccess()
    {
        var committed = await AddStoredImageAsync(
            await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg),
            SKEncodedImageFormat.Png, ProductImageModerationStatus.Pending);
        var failuresBefore = fixture.ProductImageCommitInterceptor.FailureCount;
        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        using (var response = await SendModerationAsync(
                   committed.ProductId, committed.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(failuresBefore + 1, fixture.ProductImageCommitInterceptor.FailureCount);
        }

        var rolledBack = await AddStoredImageAsync(
            await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg),
            SKEncodedImageFormat.Png, ProductImageModerationStatus.Pending);
        fixture.ProductImageCommitInterceptor.FailBeforeCommit();
        using (var response = await SendModerationAsync(
                   rolledBack.ProductId, rolledBack.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(ProductImageModerationStatus.Approved,
            (await db.Set<ProductImage>().SingleAsync(item => item.Id == committed.ImageId)).ModerationStatus);
        Assert.Equal(ProductImageModerationStatus.Pending,
            (await db.Set<ProductImage>().SingleAsync(item => item.Id == rolledBack.ImageId)).ModerationStatus);

        var unverified = await AddStoredImageAsync(
            await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg),
            SKEncodedImageFormat.Png, ProductImageModerationStatus.Pending);
        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        fixture.ProductImageVerificationInterceptor.FailNextVerification();
        using (var response = await SendModerationAsync(
                   unverified.ProductId, unverified.ImageId,
                   new { moderationStatus = "Approved" }, fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(ProductImageModerationStatus.Approved,
            (await db.Set<ProductImage>().SingleAsync(item => item.Id == unverified.ImageId)).ModerationStatus);
    }

    [Fact]
    public async Task CancellationDuringCommitIsPropagatedWithoutReturningSuccess()
    {
        var pending = await AddStoredImageAsync(
            await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg),
            SKEncodedImageFormat.Png, ProductImageModerationStatus.Pending);
        var gate = fixture.ProductImageCommitInterceptor.PauseNextCommit();
        using var cancellation = new CancellationTokenSource();
        var operation = SendModerationAsync(
            pending.ProductId, pending.ImageId,
            new { moderationStatus = "Approved" }, fixture.AdminAccessToken, cancellation.Token);
        await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
        cancellation.Cancel();
        gate.Release.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(ProductImageModerationStatus.Pending,
            (await db.Set<ProductImage>().SingleAsync(image => image.Id == pending.ImageId)).ModerationStatus);
    }

    [Fact]
    public async Task ConcurrentImageDeletionAndModerationResolveOnTheProductLock()
    {
        var product = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var pending = await AddStoredImageAsync(product, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        var supplierToken = fixture.IssueToken(product.SupplierUserId, UserRoles.Supplier);
        var operations = await Task.WhenAll(
            SendModerationAsync(pending.ProductId, pending.ImageId,
                new { moderationStatus = "Approved" }, fixture.AdminAccessToken),
            SendDeleteAsync(pending.ProductId, pending.ImageId, supplierToken));
        using var moderationResponse = operations[0];
        using var deletionResponse = operations[1];

        Assert.Equal(HttpStatusCode.NoContent, deletionResponse.StatusCode);
        Assert.Contains(moderationResponse.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
        Assert.False(File.Exists(pending.FilePath));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Set<ProductImage>().AnyAsync(image => image.Id == pending.ImageId));
    }

    private Task<HttpResponseMessage> SendModerationAsync(
        int productId, int imageId, object payload, string? token, CancellationToken cancellationToken = default) =>
        SendModerationRequestAsync(productId, imageId, JsonContent.Create(payload), token, cancellationToken);

    private Task<HttpResponseMessage> SendModerationRawAsync(
        int productId, int imageId, string body, string contentType, string? token)
    {
        var content = new StringContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return SendModerationRequestAsync(productId, imageId, content, token);
    }

    private Task<HttpResponseMessage> SendModerationRequestAsync(
        int productId, int imageId, HttpContent content, string? token, CancellationToken cancellationToken = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Put,
            $"/api/admin/products/{productId}/images/{imageId}/moderation-status") { Content = content };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return fixture.Client.SendAsync(request, cancellationToken);
    }

    private async Task AssertNotQueuedAsync(int imageId)
    {
        for (var page = 1; ; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"/api/admin/products/images/pending?page={page}&pageSize=100");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
            using var response = await fixture.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var queue = await response.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
            Assert.NotNull(queue);
            Assert.DoesNotContain(queue.Items, item => item.ImageId == imageId);
            if (page >= queue.TotalPages)
            {
                break;
            }
        }
    }
}
