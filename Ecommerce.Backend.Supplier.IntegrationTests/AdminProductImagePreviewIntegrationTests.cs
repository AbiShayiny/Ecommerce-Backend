using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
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

public sealed partial class ProductImageUploadIntegrationTests
{
    [Fact]
    public async Task AdminPreviewServesEveryModerationAndLifecycleStateWithProtectedHeaders()
    {
        var published = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);
        var pending = await AddStoredImageAsync(published, SKEncodedImageFormat.Png,
            ProductImageModerationStatus.Pending);
        var rejected = await AddStoredImageAsync(published, SKEncodedImageFormat.Jpeg,
            ProductImageModerationStatus.Rejected);
        var deactivated = await CreateStoredProductImageAsync(
            SKEncodedImageFormat.Png, lifecycle: ProductStatus.Deactivated);
        var suspended = await CreateStoredProductImageAsync(
            SKEncodedImageFormat.Jpeg, lifecycle: ProductStatus.Published, suspended: true);
        var inactiveCategoryId = await CreateInactiveCategoryAsync();
        var ineligible = await CreateStoredProductImageAsync(
            SKEncodedImageFormat.Png,
            supplierApproval: SupplierApprovalStatus.Pending,
            supplierIsActive: false,
            lifecycle: ProductStatus.Draft,
            categoryId: inactiveCategoryId);
        var ineligiblePending = await AddStoredImageAsync(
            ineligible, SKEncodedImageFormat.Jpeg, ProductImageModerationStatus.Pending);

        fixture.ProductImageMalwareScanner.Reset(ProductImageMalwareVerdict.Unavailable);
        try
        {
            foreach (var (image, expectedType) in new[]
                     {
                         (published, "image/jpeg"),
                         (pending, "image/png"),
                         (rejected, "image/jpeg"),
                         (deactivated, "image/png"),
                         (suspended, "image/jpeg"),
                         (ineligible, "image/png"),
                         (ineligiblePending, "image/jpeg")
                     })
            {
                using var request = CreateAdminPreviewRequest(image.ProductId, image.ImageId,
                    fixture.AdminAccessToken);
                request.Headers.Host = "untrusted.example";
                request.Headers.Range = new RangeHeaderValue(0, 3);
                using var response = await fixture.Client.SendAsync(request);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(expectedType, response.Content.Headers.ContentType?.MediaType);
                Assert.True(response.Headers.CacheControl?.NoStore);
                Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
                Assert.Equal("inline", response.Content.Headers.ContentDisposition?.DispositionType);
                Assert.Null(response.Content.Headers.ContentDisposition?.FileName);
                Assert.Null(response.Content.Headers.ContentRange);
                Assert.Equal(image.Bytes, await response.Content.ReadAsByteArrayAsync());

                await using var exclusive = new FileStream(
                    image.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }

            using (var approved = await GetPublicImageAsync(published))
            {
                Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            }
            foreach (var image in new[] { pending, rejected, ineligiblePending })
            {
                using var publicResponse = await GetPublicImageAsync(image);
                Assert.Equal(HttpStatusCode.NotFound, publicResponse.StatusCode);
            }

            using var suspendedPublic = await GetPublicImageAsync(suspended);
            Assert.Equal(HttpStatusCode.NotFound, suspendedPublic.StatusCode);
            Assert.Empty(fixture.ProductImageMalwareScanner.ScannedContents);
        }
        finally
        {
            fixture.ProductImageMalwareScanner.Reset();
        }
    }

    [Fact]
    public async Task AdminPreviewRequiresCurrentAdminAuthorizationBeforeOpeningStorage()
    {
        var image = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);

        var expiredAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var expiredToken = fixture.IssueExpiredToken(expiredAdmin.UserId, UserRoles.Admin);

        var revokedAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var revokedToken = fixture.IssueToken(revokedAdmin.UserId, UserRoles.Admin);
        await RevokeLatestSessionAsync(revokedAdmin.UserId);

        var inactiveAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var inactiveToken = fixture.IssueToken(inactiveAdmin.UserId, UserRoles.Admin);
        await SetAdminActiveAsync(inactiveAdmin.UserId, false);

        var staleAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var staleToken = fixture.IssueToken(staleAdmin.UserId, UserRoles.Admin);
        await IncrementAdminTokenVersionAsync(staleAdmin.UserId);

        var removedRoleAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var removedRoleToken = fixture.IssueToken(removedRoleAdmin.UserId, UserRoles.Admin);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(removedRoleAdmin.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True((await users.RemoveFromRoleAsync(user!, UserRoles.Admin)).Succeeded);
        }

        // An exclusive file handle makes any attempted private-file open fail. Each denied
        // request must still return its auth status rather than a storage failure.
        await using var exclusive = new FileStream(image.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var denied = new (string? Token, HttpStatusCode Status)[]
        {
            (null, HttpStatusCode.Unauthorized),
            ("not-a-jwt", HttpStatusCode.Unauthorized),
            (expiredToken, HttpStatusCode.Unauthorized),
            (fixture.IssueToken(buyer.UserId, UserRoles.Buyer), HttpStatusCode.Forbidden),
            (fixture.IssueToken(supplier.UserId, UserRoles.Supplier), HttpStatusCode.Forbidden),
            (revokedToken, HttpStatusCode.Unauthorized),
            (inactiveToken, HttpStatusCode.Unauthorized),
            (staleToken, HttpStatusCode.Unauthorized),
            (removedRoleToken, HttpStatusCode.Unauthorized)
        };

        foreach (var (token, expectedStatus) in denied)
        {
            using var response = await GetAdminPreviewAsync(image.ProductId, image.ImageId, token);
            Assert.Equal(expectedStatus, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
        }

        using var stillAuthorized = await GetAdminPreviewAsync(
            image.ProductId, image.ImageId, fixture.AdminAccessToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, stillAuthorized.StatusCode);
        await AssertNoStorageDetailsAsync(stillAuthorized, image);
    }

    [Fact]
    public async Task AdminPreviewUsesGenericNotFoundAndSanitizesUnsafeStoredKeys()
    {
        var first = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        var second = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);

        foreach (var (productId, imageId) in new[]
                 {
                     (int.MaxValue, first.ImageId),
                     (first.ProductId, int.MaxValue),
                     (first.ProductId, second.ImageId)
                 })
        {
            using var missing = await GetAdminPreviewAsync(productId, imageId, fixture.AdminAccessToken);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            await AssertNoStorageDetailsAsync(missing, first);
        }

        File.Delete(first.FilePath);
        using (var absentFile = await GetAdminPreviewAsync(
                   first.ProductId, first.ImageId, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, absentFile.StatusCode);
            await AssertNoStorageDetailsAsync(absentFile, first);
        }

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = await db.Set<ProductImage>().SingleAsync(candidate => candidate.Id == second.ImageId);
            db.Entry(row).Property(candidate => candidate.StorageKey).CurrentValue = "../private-file";
            await db.SaveChangesAsync();
        }

        using var unsafeKey = await GetAdminPreviewAsync(
            second.ProductId, second.ImageId, fixture.AdminAccessToken);
        Assert.Equal(HttpStatusCode.InternalServerError, unsafeKey.StatusCode);
        await AssertNoStorageDetailsAsync(unsafeKey, second);
        Assert.DoesNotContain("../private-file", await unsafeKey.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AdminPreviewIsReadOnlyAndAlreadyOpenedStreamSurvivesCommittedDeletion()
    {
        var image = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        _ = fixture.IssueToken(admin.UserId, UserRoles.Admin);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(candidate => candidate.Id == admin.UserId);
        var preview = scope.ServiceProvider.GetRequiredService<IAdminProductImagePreviewService>();
        var result = await preview.RetrieveAsync(
            new AuthenticatedJwtAccount(admin.UserId, user.TokenVersion),
            image.ProductId,
            image.ImageId,
            default);

        Assert.Equal(AdminProductImagePreviewStatus.Retrieved, result.Status);
        Assert.Equal("image/png", result.ContentType);
        Assert.NotNull(result.Content);
        Assert.Null(db.Database.CurrentTransaction);

        var productRecord = await db.Set<ProductEntity>().Include(candidate => candidate.Images)
            .SingleAsync(candidate => candidate.Id == image.ProductId);
        Assert.True(productRecord.TrySuspend("Synthetic Admin preview concurrency fixture.", DateTime.UtcNow));
        await db.SaveChangesAsync();
        using (var stillPreviewable = await GetAdminPreviewAsync(
                   image.ProductId, image.ImageId, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, stillPreviewable.StatusCode);
            Assert.Equal(image.Bytes, await stillPreviewable.Content.ReadAsByteArrayAsync());
        }
        using (var publiclyRevoked = await GetPublicImageAsync(image))
        {
            Assert.Equal(HttpStatusCode.NotFound, publiclyRevoked.StatusCode);
        }

        var row = await db.Set<ProductImage>().SingleAsync(candidate => candidate.Id == image.ImageId);
        var product = await db.Set<ProductImage>().AsNoTracking()
            .Where(candidate => candidate.Id == image.ImageId)
            .Select(candidate => new { candidate.ProductId, candidate.ModerationStatus, candidate.IsPrimary, candidate.DisplayOrder })
            .SingleAsync();
        db.Set<ProductImage>().Remove(row);
        await db.SaveChangesAsync();
        File.Delete(image.FilePath);

        try
        {
            Assert.Equal(image.Bytes, await ReadAllAsync(result.Content!));
            Assert.Equal(image.ProductId, product.ProductId);
            Assert.Equal(ProductImageModerationStatus.Approved, product.ModerationStatus);
            Assert.True(product.IsPrimary);
            Assert.Equal(0, product.DisplayOrder);
        }
        finally
        {
            await result.Content!.DisposeAsync();
        }

        using var subsequentRequest = await GetAdminPreviewAsync(
            image.ProductId, image.ImageId, fixture.AdminAccessToken);
        Assert.Equal(HttpStatusCode.NotFound, subsequentRequest.StatusCode);
    }

    [Fact]
    public async Task Api09RelativePreviewReferenceResolvesWithAdminHeaderAndRemainsPrivate()
    {
        var image = await CreateStoredProductImageAsync(SKEncodedImageFormat.Png);
        var pending = await AddStoredImageAsync(
            image, SKEncodedImageFormat.Jpeg, ProductImageModerationStatus.Pending);
        fixture.ProductImageMalwareScanner.Reset(ProductImageMalwareVerdict.Unavailable);

        using var queueRequest = new HttpRequestMessage(
            HttpMethod.Get, "/api/admin/products/images/pending?pageSize=100");
        queueRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
        queueRequest.Headers.Host = "untrusted.example";
        using var listing = await fixture.Client.SendAsync(queueRequest);

        Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
        Assert.True(listing.Headers.CacheControl?.NoStore);
        var json = await listing.Content.ReadAsStringAsync();
        Assert.DoesNotContain("untrusted.example", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fixture.AdminAccessToken, json, StringComparison.Ordinal);
        Assert.DoesNotContain(pending.StorageKey, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fixture.ProductImageStorageRoot, json, StringComparison.OrdinalIgnoreCase);
        var queue = await listing.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
        Assert.NotNull(queue);
        var item = Assert.Single(queue!.Items, candidate => candidate.ProductId == pending.ProductId &&
            candidate.ImageId == pending.ImageId);
        Assert.Equal($"/api/admin/products/{pending.ProductId}/images/{pending.ImageId}", item.PreviewUrl);

        using (var anonymous = await GetAdminPreviewAsync(pending.ProductId, pending.ImageId, null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        using (var imageResponse = await GetAdminPreviewAsync(
                   pending.ProductId, pending.ImageId, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, imageResponse.StatusCode);
            Assert.Equal(pending.Bytes, await imageResponse.Content.ReadAsByteArrayAsync());
        }

        Assert.Empty(fixture.ProductImageMalwareScanner.ScannedContents);
        fixture.ProductImageMalwareScanner.Reset();
    }

    [Fact]
    public async Task AdminPreviewSanitizesTemporaryDatabaseAndUnexpectedFailures()
    {
        var image = await CreateStoredProductImageAsync(SKEncodedImageFormat.Jpeg);

        fixture.CommandInterceptor.FailNextAdminProductImagePreviewKeyQuery(temporaryDatabaseFailure: true);
        using (var unavailable = await GetAdminPreviewAsync(
                   image.ProductId, image.ImageId, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            await AssertNoStorageDetailsAsync(unavailable, image);
            var body = await unavailable.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Synthetic temporary database failure", body, StringComparison.Ordinal);
        }

        fixture.CommandInterceptor.FailNextAdminProductImagePreviewKeyQuery(temporaryDatabaseFailure: false);
        using var failed = await GetAdminPreviewAsync(
            image.ProductId, image.ImageId, fixture.AdminAccessToken);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        await AssertNoStorageDetailsAsync(failed, image);
        var failureBody = await failed.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Synthetic private SQL details", failureBody, StringComparison.Ordinal);
        Assert.DoesNotContain("InjectedIntegrationDatabaseFailureException", failureBody, StringComparison.Ordinal);
    }

    private async Task<HttpResponseMessage> GetAdminPreviewAsync(
        int productId,
        int imageId,
        string? token)
    {
        using var request = CreateAdminPreviewRequest(productId, imageId, token);
        return await fixture.Client.SendAsync(request);
    }

    private static HttpRequestMessage CreateAdminPreviewRequest(int productId, int imageId, string? token)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get, $"/api/admin/products/{productId}/images/{imageId}");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private async Task RevokeLatestSessionAsync(Guid userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var session = await db.AuthSessions.Where(candidate => candidate.UserId == userId)
            .OrderByDescending(candidate => candidate.CreatedAtUtc).FirstAsync();
        session.RevokedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private async Task SetAdminActiveAsync(Guid userId, bool isActive)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.IsActive = isActive;
        await db.SaveChangesAsync();
    }

    private async Task IncrementAdminTokenVersionAsync(Guid userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.TokenVersion++;
        await db.SaveChangesAsync();
    }
}
