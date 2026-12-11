using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Category;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

[Collection("Product Image SQL Integration")]
public sealed class AdminPendingProductImagesIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task ImageModerationDiscoveryFiltersEveryStateAndReturnsOnlyPrivatePreviewRoutes()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var product = await CreateProductAsync(supplier.SupplierId, fixture.RegistrationCategoryId);
        try
        {
            foreach (var status in new[] { "Pending", "Approved", "Rejected" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"/api/admin/products/images/moderation?moderationStatus={status}&search={Uri.EscapeDataString(product.ProductName)}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
                using var response = await fixture.Client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var page = await response.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
                var item = Assert.Single(page!.Items);
                Assert.Equal(status, item.ModerationStatus);
                Assert.Equal(product.ProductId, item.ProductId);
                Assert.Equal($"/api/admin/products/{product.ProductId}/images/{item.ImageId}", item.PreviewUrl);
            }
            using var anonymous = await fixture.Client.GetAsync("/api/admin/products/images/moderation");
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        finally
        {
            await DeleteProductsAsync([product.ProductId]);
        }
    }

    [Fact]
    public async Task ProductModerationDiscoveryFindsProductsWithoutPendingImagesAndFiltersAuthoritatively()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var suspended = await CreateProductWithoutImagesAsync(supplier.SupplierId, fixture.RegistrationCategoryId, suspended: true);
        var active = await CreateProductWithoutImagesAsync(supplier.SupplierId, fixture.RegistrationCategoryId, suspended: false);
        try
        {
        using var anonymous = await fixture.Client.GetAsync("/api/admin/products/moderation");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var response = await fixture.Client.GetAsync(
            "/api/admin/products/moderation?moderationStatus=Suspended&productStatus=Draft&page=1&pageSize=10");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "/api/admin/products/moderation?moderationStatus=Suspended&productStatus=Draft&page=1&pageSize=10");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
        using var authorized = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
        var page = await authorized.Content.ReadFromJsonAsync<AdminProductModerationPage>();
        var found = Assert.Single(page!.Items);
        Assert.Equal(suspended.ProductId, found.ProductId);
        Assert.Equal("Suspended", found.ModerationStatus);
        Assert.Equal("Synthetic product suspension.", found.SuspensionReason);
        Assert.Equal(0, found.PendingImageCount);
        Assert.DoesNotContain(page.Items, item => item.ProductId == active.ProductId);
        Assert.Equal(1, page.TotalCount);
        using var invalid = await fixture.Client.GetAsync(
            "/api/admin/products/moderation?moderationStatus=Invented");
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        }
        finally
        {
            await DeleteProductsAsync([suspended.ProductId, active.ProductId]);
        }
    }

    [Fact]
    public async Task AdminQueueReturnsOnlyPendingImagesAcrossLifecycleStatesWithoutTouchingStorageOrRecords()
    {
        var activeSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var rejectedSupplier = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Rejected, rejectionReason: "Synthetic supplier review result.");
        var inactiveSupplier = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Pending, isActive: false);
        var inactiveCategoryId = await CreateCategoryAsync(isActive: false);

        var published = await CreateProductAsync(activeSupplier.SupplierId, fixture.RegistrationCategoryId,
            publish: true);
        var deactivated = await CreateProductAsync(activeSupplier.SupplierId, fixture.RegistrationCategoryId,
            deactivate: true);
        var suspended = await CreateProductAsync(rejectedSupplier.SupplierId, fixture.RegistrationCategoryId,
            suspend: true);
        var inactiveCategory = await CreateProductAsync(inactiveSupplier.SupplierId, inactiveCategoryId);
        var deleted = await CreateProductAsync(activeSupplier.SupplierId, fixture.RegistrationCategoryId,
            includeApproved: false, includeRejected: false);
        var productIds = new[]
        {
            published.ProductId, deactivated.ProductId, suspended.ProductId,
            inactiveCategory.ProductId, deleted.ProductId
        };
        var pendingIds = new[]
        {
            published.PendingImageId, deactivated.PendingImageId, suspended.PendingImageId,
            inactiveCategory.PendingImageId
        };

        try
        {
        await DeleteImageAsync(deleted.ProductId, deleted.PendingImageId);
        await using (var deletedRowScope = fixture.Services.CreateAsyncScope())
        {
            var db = deletedRowScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Set<ProductImage>().AnyAsync(image => image.Id == deleted.PendingImageId));
        }
        var before = await ReadStateAsync(productIds);
        // Model an absent file inside an otherwise configured private storage layout.
        // A missing Images directory is a storage outage (503), not a missing leaf (404).
        Directory.CreateDirectory(Path.Combine(fixture.ProductImageStorageRoot, "Images"));
        var storageBefore = GetProductImageStorageFileSnapshot();
        fixture.ProductImageMalwareScanner.Reset(ProductImageMalwareVerdict.Unavailable);

        using var response = await GetPendingAsync(
            fixture.AdminAccessToken, host: "untrusted.example");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("Synthetic image test product", json, StringComparison.Ordinal);
        Assert.DoesNotContain("storageKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fixture.ProductImageStorageRoot, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(activeSupplier.Email, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(rejectedSupplier.Email, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(inactiveSupplier.Email, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PasswordHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecurityStamp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TokenVersion", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OwnerNicNumber", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OwnerResidentialAddress", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("imageUrl", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("untrusted.example", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(fixture.AdminAccessToken, json, StringComparison.Ordinal);
        foreach (var storageKey in new[]
                 {
                     published.PendingStorageKey,
                     deactivated.PendingStorageKey,
                     suspended.PendingStorageKey,
                     inactiveCategory.PendingStorageKey,
                     deleted.PendingStorageKey
                 })
        {
            Assert.DoesNotContain(storageKey, json, StringComparison.Ordinal);
        }

        var result = await response.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
        Assert.NotNull(result);
        Assert.Equal(1, result.Page);
        Assert.Equal(25, result.PageSize);
        Assert.Equal(4, result.TotalCount);
        Assert.Equal(1, result.TotalPages);
        Assert.False(result.HasPreviousPage);
        Assert.False(result.HasNextPage);
        Assert.Equal(pendingIds.Order(), result.Items.Select(item => item.ImageId));
        Assert.All(result.Items, item =>
        {
            Assert.Equal("Pending", item.ModerationStatus);
            Assert.False(item.IsPrimary);
            Assert.DoesNotContain("storage", item.GetType().GetProperties().Select(property => property.Name),
                StringComparer.OrdinalIgnoreCase);
            Assert.Equal($"/api/admin/products/{item.ProductId}/images/{item.ImageId}", item.PreviewUrl);
        });

        var publishedItem = Assert.Single(result.Items, item => item.ProductId == published.ProductId);
        Assert.Equal(published.ProductName, publishedItem.ProductName);
        Assert.Equal(published.SupplierId, publishedItem.SupplierId);
        Assert.Equal(await ReadSupplierBusinessNameAsync(published.SupplierId), publishedItem.SupplierBusinessName);
        Assert.Equal("Published", publishedItem.ProductStatus);
        Assert.Equal("Approved", publishedItem.SupplierApprovalStatus);
        Assert.True(publishedItem.SupplierAccountActive);
        Assert.True(publishedItem.CategoryActive);
        Assert.Equal(0, publishedItem.DisplayOrder);
        var deactivatedItem = Assert.Single(result.Items, item => item.ProductId == deactivated.ProductId);
        Assert.Equal(deactivated.ProductName, deactivatedItem.ProductName);
        Assert.Equal(deactivated.SupplierId, deactivatedItem.SupplierId);
        Assert.Equal("Deactivated", deactivatedItem.ProductStatus);
        var suspendedItem = Assert.Single(result.Items, item => item.ProductId == suspended.ProductId);
        Assert.Equal(suspended.ProductName, suspendedItem.ProductName);
        Assert.Equal(suspended.SupplierId, suspendedItem.SupplierId);
        Assert.Equal(await ReadSupplierBusinessNameAsync(suspended.SupplierId), suspendedItem.SupplierBusinessName);
        Assert.Equal("Suspended", suspendedItem.ProductModerationStatus);
        Assert.Equal("Rejected", suspendedItem.SupplierApprovalStatus);
        var inactiveCategoryItem = Assert.Single(result.Items, item => item.ProductId == inactiveCategory.ProductId);
        Assert.Equal(inactiveCategory.ProductName, inactiveCategoryItem.ProductName);
        Assert.Equal(inactiveCategory.SupplierId, inactiveCategoryItem.SupplierId);
        Assert.Equal(await ReadSupplierBusinessNameAsync(inactiveCategory.SupplierId),
            inactiveCategoryItem.SupplierBusinessName);
        Assert.Equal("Pending", inactiveCategoryItem.SupplierApprovalStatus);
        Assert.False(inactiveCategoryItem.SupplierAccountActive);
        Assert.False(inactiveCategoryItem.CategoryActive);

        using (var preview = await GetAdminPreviewAsync(
                   published.ProductId, published.PendingImageId, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, preview.StatusCode);
        }

        using var publicPendingImage = await fixture.Client.GetAsync(
            $"/api/products/{published.ProductId}/images/{published.PendingImageId}");
        Assert.Equal(HttpStatusCode.NotFound, publicPendingImage.StatusCode);
        var after = await ReadStateAsync(productIds);
        Assert.Equal(before.Images, after.Images);
        Assert.Equal(before.Products, after.Products);
        Assert.Equal(before.Suppliers, after.Suppliers);
        Assert.Equal(before.Categories, after.Categories);
        Assert.Equal(storageBefore, GetProductImageStorageFileSnapshot());
        Assert.Empty(fixture.ProductImageMalwareScanner.ScannedContents);
        Assert.False(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", published.PendingStorageKey)));
        }
        finally
        {
            await DeleteProductsAsync(productIds);
        }
    }

    [Fact]
    public async Task PaginationUsesPendingFilteredCountsStableOrderingAndEmptyPageConventions()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var products = new List<SeededProduct>();
        try
        {
            for (var index = 0; index < 3; index++)
            {
                products.Add(await CreateProductAsync(supplier.SupplierId, fixture.RegistrationCategoryId,
                    includeApproved: index == 0, includeRejected: index == 0));
            }

            using (var defaults = await GetPendingAsync(fixture.AdminAccessToken))
            {
                Assert.Equal(HttpStatusCode.OK, defaults.StatusCode);
                var page = await defaults.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
                Assert.NotNull(page);
                Assert.Equal(1, page.Page);
                Assert.Equal(25, page.PageSize);
                Assert.Equal(3, page.TotalCount);
                Assert.Equal(1, page.TotalPages);
                Assert.Equal(page.Items.Select(item => item.ImageId).Order(), page.Items.Select(item => item.ImageId));
            }

            using var first = await GetPendingAsync(fixture.AdminAccessToken, "?page=1&pageSize=2");
            using var second = await GetPendingAsync(fixture.AdminAccessToken, "?page=2&pageSize=2");
            var firstPage = await first.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
            var secondPage = await second.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Equal(2, firstPage?.Items.Count);
            Assert.Equal(1, secondPage?.Items.Count);
            Assert.Equal(2, firstPage?.TotalPages);
            Assert.True(firstPage?.HasNextPage);
            Assert.True(secondPage?.HasPreviousPage);
            Assert.Empty(firstPage!.Items.Select(item => item.ImageId)
                .Intersect(secondPage!.Items.Select(item => item.ImageId)));
            Assert.Equal(products.Select(product => product.PendingImageId).Order(),
                firstPage.Items.Concat(secondPage.Items).Select(item => item.ImageId).Order());

            using var maxPageSize = await GetPendingAsync(fixture.AdminAccessToken, "?pageSize=100");
            var maximum = await maxPageSize.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
            Assert.Equal(HttpStatusCode.OK, maxPageSize.StatusCode);
            Assert.Equal(100, maximum?.PageSize);
            Assert.Equal(3, maximum?.Items.Count);

            using var beyond = await GetPendingAsync(fixture.AdminAccessToken, "?page=3&pageSize=2");
            var beyondPage = await beyond.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
            Assert.Equal(HttpStatusCode.OK, beyond.StatusCode);
            Assert.Empty(beyondPage!.Items);
            Assert.Equal(3, beyondPage.TotalCount);
            Assert.Equal(2, beyondPage.TotalPages);
            Assert.True(beyondPage.HasPreviousPage);
            Assert.False(beyondPage.HasNextPage);

            using var largeValidPage = await GetPendingAsync(
                fixture.AdminAccessToken, "?page=2147483647&pageSize=1");
            var largePage = await largeValidPage.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
            Assert.Equal(HttpStatusCode.OK, largeValidPage.StatusCode);
            Assert.Empty(largePage!.Items);
            Assert.Equal(3, largePage.TotalCount);
        }
        finally
        {
            await DeleteProductsAsync(products.Select(product => product.ProductId));
        }
    }

    [Fact]
    public async Task EmptyQueueReturnsAnEmptyNoStorePage()
    {
        using var response = await GetPendingAsync(fixture.AdminAccessToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var result = await response.Content.ReadFromJsonAsync<AdminPendingProductImagesResponse>();
        Assert.NotNull(result);
        Assert.Empty(result.Items);
        Assert.Equal(0, result.TotalCount);
        Assert.Equal(0, result.TotalPages);
        Assert.Equal(25, result.PageSize);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?page=-1")]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=-1")]
    [InlineData("?pageSize=101")]
    [InlineData("?page=not-a-number")]
    [InlineData("?pageSize=1.5")]
    [InlineData("?page=2147483647&pageSize=100")]
    public async Task InvalidPaginationValuesReturnNoStoreBadRequest(string query)
    {
        using var response = await GetPendingAsync(fixture.AdminAccessToken, query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task AdminAuthorizationUsesCurrentJwtAccountSessionAndRoleState()
    {
        using (var anonymous = await GetPendingAsync(token: null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.True(anonymous.Headers.CacheControl?.NoStore);
        }

        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        using (var response = await GetPendingAsync(fixture.IssueToken(buyer.UserId, UserRoles.Buyer)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        using (var response = await GetPendingAsync(fixture.IssueToken(supplier.UserId, UserRoles.Supplier)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using (var invalid = await GetPendingAsync("not-a-valid-jwt"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        }

        var expiredAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        using (var expired = await GetPendingAsync(fixture.IssueExpiredToken(expiredAdmin.UserId, UserRoles.Admin)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        }

        var revokedAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var revokedToken = fixture.IssueToken(revokedAdmin.UserId, UserRoles.Admin);
        var sessionId = Guid.Parse(new JwtSecurityTokenHandler().ReadJwtToken(revokedToken)
            .Claims.Single(claim => claim.Type == JwtOptions.SessionClaimType).Value);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var session = await db.AuthSessions.SingleAsync(candidate => candidate.Id == sessionId);
            session.RevokedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        using (var revoked = await GetPendingAsync(revokedToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        }

        var inactiveAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var inactiveToken = fixture.IssueToken(inactiveAdmin.UserId, UserRoles.Admin);
        await SetActiveAsync(inactiveAdmin.UserId, false);
        using (var inactive = await GetPendingAsync(inactiveToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, inactive.StatusCode);
        }

        var staleAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var staleToken = fixture.IssueToken(staleAdmin.UserId, UserRoles.Admin);
        await IncrementTokenVersionAsync(staleAdmin.UserId);
        using (var stale = await GetPendingAsync(staleToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        }

        var removedRoleAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var removedRoleToken = fixture.IssueToken(removedRoleAdmin.UserId, UserRoles.Admin);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(removedRoleAdmin.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True((await userManager.RemoveFromRoleAsync(user!, UserRoles.Admin)).Succeeded);
        }
        using (var removedRole = await GetPendingAsync(removedRoleToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, removedRole.StatusCode);
            Assert.True(removedRole.Headers.CacheControl?.NoStore);
        }

        using var currentAdmin = await GetPendingAsync(fixture.AdminAccessToken);
        Assert.Equal(HttpStatusCode.OK, currentAdmin.StatusCode);
    }

    [Fact]
    public async Task RecognizedDatabaseOutageAndUnexpectedFailureAreSanitized()
    {
        fixture.CommandInterceptor.FailNextAdminPendingProductImageQuery(temporaryDatabaseFailure: true);
        using (var unavailable = await GetPendingAsync(fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.True(unavailable.Headers.CacheControl?.NoStore);
            var body = await unavailable.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Synthetic temporary database failure", body, StringComparison.Ordinal);
        }

        fixture.CommandInterceptor.FailNextAdminPendingProductImageQuery(temporaryDatabaseFailure: false);
        using var failed = await GetPendingAsync(fixture.AdminAccessToken);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.True(failed.Headers.CacheControl?.NoStore);
        var failedBody = await failed.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Synthetic private SQL details", failedBody, StringComparison.Ordinal);
        Assert.DoesNotContain("InjectedIntegrationDatabaseFailureException", failedBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServicePropagatesRequestCancellation()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<Ecommerce_Backend.Application.Services.Interfaces.Admin.IAdminPendingProductImagesService>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListAsync(
            new AuthenticatedJwtAccount(fixture.AdminUserId, 0),
            new AdminPendingProductImagesQuery(),
            cancellation.Token));
    }

    private async Task<SeededProduct> CreateProductAsync(
        int supplierId,
        int categoryId,
        bool publish = false,
        bool deactivate = false,
        bool suspend = false,
        bool includeApproved = true,
        bool includeRejected = true)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Use a valid database-owned key but intentionally do not create the file: the queue
        // remains database-only and previewing this row must produce the generic missing-file 404.
        var pendingStorageKey = fixture.Services
            .GetRequiredService<IProductImageStorage>()
            .GenerateStorageKey();
        var productName = $"Synthetic image test product {Guid.NewGuid():N}";
        var product = new ProductEntity
        {
            SupplierId = supplierId,
            CategoryId = categoryId,
            Name = productName,
            Description = "Synthetic pending Product Image queue fixture.",
            Price = 5.00m,
            StockQuantity = 1,
            WarrantyDurationMonths = 1,
            CreatedAt = DateTime.UtcNow
        };
        Assert.True(product.TryAddImage(new ProductImage(pendingStorageKey)));
        if (includeApproved)
        {
            Assert.True(product.TryAddImage(new ProductImage($"private-approved-key-{Guid.NewGuid():N}")));
        }
        if (includeRejected)
        {
            Assert.True(product.TryAddImage(new ProductImage($"private-rejected-key-{Guid.NewGuid():N}")));
        }

        await db.Set<ProductEntity>().AddAsync(product);
        await db.SaveChangesAsync();

        if (includeApproved)
        {
            var approvedImage = product.Images[1];
            Assert.True(product.TryApproveImage(approvedImage.Id));
            Assert.True(product.TrySetPrimaryImage(approvedImage.Id));
        }
        if (includeRejected)
        {
            var rejectedImage = product.Images[^1];
            Assert.True(product.TryRejectImage(rejectedImage.Id, "Synthetic moderation rejection."));
        }
        if (publish || deactivate)
        {
            Assert.True(product.TryPublish());
        }
        if (deactivate)
        {
            Assert.True(product.TryDeactivate());
        }
        if (suspend)
        {
            Assert.True(product.TrySuspend("Synthetic product suspension.", DateTime.UtcNow));
        }
        await db.SaveChangesAsync();

        return new SeededProduct(product.Id, product.Images[0].Id, pendingStorageKey,
            productName, supplierId);
    }

    private async Task<(int ProductId, string Name)> CreateProductWithoutImagesAsync(int supplierId, int categoryId, bool suspended)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new ProductEntity
        {
            SupplierId = supplierId, CategoryId = categoryId, Name = $"Synthetic moderation discovery {Guid.NewGuid():N}",
            Description = "Fixture without pending images", Price = 7m, StockQuantity = 0,
            WarrantyDurationMonths = 0, CreatedAt = DateTime.UtcNow
        };
        if (suspended) Assert.True(product.TrySuspend("Synthetic product suspension.", DateTime.UtcNow));
        db.Set<ProductEntity>().Add(product);
        await db.SaveChangesAsync();
        return (product.Id, product.Name);
    }

    private async Task<int> CreateCategoryAsync(bool isActive)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var category = new Category
        {
            Code = $"api09-{Guid.NewGuid():N}",
            Name = $"API09 synthetic category {Guid.NewGuid():N}",
            Description = "Synthetic integration-test category.",
            IsActive = isActive
        };
        await db.Set<Category>().AddAsync(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private async Task DeleteImageAsync(int productId, int imageId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var deletedRows = await db.Set<ProductImage>()
            .Where(image => image.ProductId == productId && image.Id == imageId)
            .ExecuteDeleteAsync();
        Assert.Equal(1, deletedRows);
    }

    private async Task DeleteProductsAsync(IEnumerable<int> productIds)
    {
        var ids = productIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<ProductImage>().Where(image => ids.Contains(image.ProductId)).ExecuteDeleteAsync();
        await db.Set<ProductEntity>().Where(product => ids.Contains(product.Id)).ExecuteDeleteAsync();
    }

    private async Task<QueueState> ReadStateAsync(IEnumerable<int> productIds)
    {
        var ids = productIds.ToArray();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var images = await db.Set<ProductImage>().AsNoTracking()
            .Where(image => ids.Contains(image.ProductId)).OrderBy(image => image.Id)
            .Select(image => new ImageState(image.Id, (int)image.ModerationStatus,
                image.DisplayOrder, image.IsPrimary)).ToArrayAsync();
        var products = await db.Set<ProductEntity>().AsNoTracking()
            .Where(product => ids.Contains(product.Id)).OrderBy(product => product.Id)
            .Select(product => new ProductStateSnapshot(
                product.Id, (int)product.Status, (int)product.ModerationStatus)).ToArrayAsync();
        var suppliers = await (
            from supplier in db.Suppliers.AsNoTracking()
            join user in db.Users.AsNoTracking()
                on supplier.ApplicationUserId equals user.Id
            where db.Set<ProductEntity>().Any(product =>
                ids.Contains(product.Id) && product.SupplierId == supplier.Id)
            orderby supplier.Id
            select new SupplierStateSnapshot(
                supplier.Id, (int)supplier.ApprovalStatus, user.IsActive))
            .ToArrayAsync();
        var categories = await db.Set<Category>().AsNoTracking()
            .Where(category => db.Set<ProductEntity>().Any(product => ids.Contains(product.Id) && product.CategoryId == category.Id))
            .OrderBy(category => category.Id)
            .Select(category => new CategoryStateSnapshot(category.Id, category.IsActive))
            .ToArrayAsync();
        return new QueueState(images, products, suppliers, categories);
    }

    private async Task<string> ReadSupplierBusinessNameAsync(int supplierId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Suppliers.AsNoTracking()
            .Where(supplier => supplier.Id == supplierId)
            .Select(supplier => supplier.BusinessName)
            .SingleAsync();
    }

    private string[] GetProductImageStorageFileSnapshot() =>
        Directory.GetFiles(fixture.ProductImageStorageRoot, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(fixture.ProductImageStorageRoot, path))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private async Task<HttpResponseMessage> GetPendingAsync(
        string? token,
        string query = "",
        string? host = null)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, "/api/admin/products/images/pending" + query);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (host is not null)
        {
            request.Headers.Host = host;
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> GetAdminPreviewAsync(
        int productId,
        int imageId,
        string? token)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, $"/api/admin/products/{productId}/images/{imageId}");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task SetActiveAsync(Guid userId, bool isActive)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.IsActive = isActive;
        await db.SaveChangesAsync();
    }

    private async Task IncrementTokenVersionAsync(Guid userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.TokenVersion++;
        await db.SaveChangesAsync();
    }

    private sealed record SeededProduct(
        int ProductId,
        int PendingImageId,
        string PendingStorageKey,
        string ProductName,
        int SupplierId);
    private sealed record ImageState(int Id, int ModerationStatus, int DisplayOrder, bool IsPrimary);
    private sealed record ProductStateSnapshot(int Id, int ProductStatus, int ProductModerationStatus);
    private sealed record SupplierStateSnapshot(int Id, int ApprovalStatus, bool AccountActive);
    private sealed record CategoryStateSnapshot(int Id, bool IsActive);
    private sealed record QueueState(
        ImageState[] Images,
        ProductStateSnapshot[] Products,
        SupplierStateSnapshot[] Suppliers,
        CategoryStateSnapshot[] Categories);
}
