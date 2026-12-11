using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductImageUploadIntegrationTests
{
    [Theory]
    [InlineData(ProductImageModerationStatus.Pending, ProductStatus.Draft)]
    [InlineData(ProductImageModerationStatus.Rejected, ProductStatus.Draft)]
    [InlineData(ProductImageModerationStatus.Approved, ProductStatus.Published)]
    [InlineData(ProductImageModerationStatus.Pending, ProductStatus.Deactivated)]
    public async Task DeletesOwnPendingRejectedAndEligibleApprovedImagesAfterCommit(
        ProductImageModerationStatus moderationStatus,
        ProductStatus lifecycle)
    {
        var supplier = await CreateApprovedSupplierAsync();
        var states = lifecycle is ProductStatus.Published or ProductStatus.Deactivated
            ? new[] { moderationStatus, ProductImageModerationStatus.Approved }
            : new[] { moderationStatus, ProductImageModerationStatus.Pending };
        var product = await CreateImageProductAsync(supplier.SupplierId, states, lifecycle);
        var deleted = product.Images[0];
        var untouched = product.Images[1];
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var otherProduct = await CreateImageProductAsync(
            supplier.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);

        using var response = await SendDeleteAsync(product.Id, deleted.Id, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(deleted.StorageKey, await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == deleted.Id));
        Assert.NotNull(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == untouched.Id));
        Assert.NotNull(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.ProductId == otherProduct.Id));
        Assert.False(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", deleted.StorageKey)));
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", untouched.StorageKey)));
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", otherProduct.Images[0].StorageKey)));

        var remainingProduct = await db.Set<ProductEntity>().Include(candidate => candidate.Images)
            .SingleAsync(candidate => candidate.Id == product.Id);
        Assert.Equal(lifecycle, remainingProduct.Status);
        Assert.Equal(ProductModerationStatus.Active, remainingProduct.ModerationStatus);
        Assert.Equal(0, remainingProduct.Images.Single().DisplayOrder);
    }

    [Fact]
    public async Task DeletesOnlyDraftImageAndMissingPhysicalFileIdempotentlyThenReturnsNotFound()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(
            supplier.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var image = product.Images[0];
        File.Delete(Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey));
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        using (var deleted = await SendDeleteAsync(product.Id, image.Id, token))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            Assert.Empty(await deleted.Content.ReadAsByteArrayAsync());
        }

        using var repeated = await SendDeleteAsync(product.Id, image.Id, token);
        Assert.Equal(HttpStatusCode.NotFound, repeated.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await db.Set<ProductImage>().Where(candidate => candidate.ProductId == product.Id).ToListAsync());
        Assert.False(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey)));
    }

    [Fact]
    public async Task LastApprovedImageAndSuspendedProductAreRejectedWithoutChangingDatabaseOrFiles()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var published = await CreateImageProductAsync(
            supplier.SupplierId, [ProductImageModerationStatus.Approved], ProductStatus.Published);
        var suspended = await CreateImageProductAsync(
            supplier.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft, suspended: true);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        using (var lastApproved = await SendDeleteAsync(published.Id, published.Images[0].Id, token))
            Assert.Equal(HttpStatusCode.Conflict, lastApproved.StatusCode);
        using (var suspendedImage = await SendDeleteAsync(suspended.Id, suspended.Images[0].Id, token))
            Assert.Equal(HttpStatusCode.Conflict, suspendedImage.StatusCode);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.NotNull(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == published.Images[0].Id));
        Assert.NotNull(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == suspended.Images[0].Id));
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", published.Images[0].StorageKey)));
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", suspended.Images[0].StorageKey)));
    }

    [Fact]
    public async Task DeactivatedProductMayLoseItsOnlyApprovedImageWithoutLifecycleChange()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Approved], ProductStatus.Deactivated);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        using var response = await SendDeleteAsync(product.Id, product.Images[0].Id, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persisted = await db.Set<ProductEntity>().Include(candidate => candidate.Images)
            .SingleAsync(candidate => candidate.Id == product.Id);
        Assert.Equal(ProductStatus.Deactivated, persisted.Status);
        Assert.Empty(persisted.Images);
        Assert.False(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey)));
    }

    [Fact]
    public async Task PrimaryDeletionCompactsOrderWithoutPromotingAndKeepsPublicCoverFallback()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(
            supplier.SupplierId,
            [ProductImageModerationStatus.Approved, ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved],
            ProductStatus.Published,
            primaryIndex: 0);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        using var response = await SendDeleteAsync(product.Id, product.Images[0].Id, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var remaining = await db.Set<ProductEntity>().Include(candidate => candidate.Images)
            .SingleAsync(candidate => candidate.Id == product.Id);
        Assert.Equal(ProductStatus.Published, remaining.Status);
        Assert.Equal(2, remaining.Images.Count);
        Assert.Equal(new[] { 0, 1 }, remaining.Images.OrderBy(image => image.DisplayOrder).Select(image => image.DisplayOrder));
        Assert.All(remaining.Images, image => Assert.False(image.IsPrimary));
        Assert.Equal(product.Images[2].Id, remaining.GetPublicCoverImage()?.Id);
        Assert.Equal(ProductImageModerationStatus.Pending,
            remaining.Images.Single(image => image.Id == product.Images[1].Id).ModerationStatus);
        using var publicDetailResponse = await fixture.Client.GetAsync($"/api/products/{product.Id}");
        Assert.Equal(HttpStatusCode.OK, publicDetailResponse.StatusCode);
        var publicDetail = await publicDetailResponse.Content.ReadFromJsonAsync<ProductDetailResponse>();
        Assert.NotNull(publicDetail);
        Assert.DoesNotContain(publicDetail.Images, image => image.Id == product.Images[0].Id);
        Assert.Equal(product.Images[2].Id, Assert.Single(publicDetail.Images, image => image.IsCoverImage).Id);
    }

    [Fact]
    public async Task NonPrimaryDeletionPreservesExistingPrimaryImage()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Approved, ProductImageModerationStatus.Approved],
            ProductStatus.Published,
            primaryIndex: 0);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        using var response = await SendDeleteAsync(product.Id, product.Images[1].Id, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var remaining = await db.Set<ProductEntity>().Include(candidate => candidate.Images)
            .SingleAsync(candidate => candidate.Id == product.Id);
        var onlyImage = Assert.Single(remaining.Images);
        Assert.Equal(product.Images[0].Id, onlyImage.Id);
        Assert.True(onlyImage.IsPrimary);
        Assert.Equal(0, onlyImage.DisplayOrder);
    }

    [Fact]
    public async Task AuthorizationAndOwnershipFailuresArePrivacyPreserving()
    {
        var owner = await CreateApprovedSupplierAsync();
        var other = await CreateApprovedSupplierAsync();
        var ownProduct = await CreateImageProductAsync(owner.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var ownSecond = await CreateImageProductAsync(owner.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var foreignProduct = await CreateImageProductAsync(other.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(owner.UserId, UserRoles.Supplier);

        await AssertDeleteStatusAsync(ownProduct.Id, ownProduct.Images[0].Id, null, HttpStatusCode.Unauthorized);
        await AssertDeleteStatusAsync(ownProduct.Id, ownProduct.Images[0].Id, "not-a-jwt", HttpStatusCode.Unauthorized);
        await AssertDeleteStatusAsync(ownProduct.Id, ownProduct.Images[0].Id,
            fixture.IssueExpiredToken(owner.UserId, UserRoles.Supplier), HttpStatusCode.Unauthorized);
        var (buyerId, _) = await fixture.CreateUserAsync(UserRoles.Buyer);
        await AssertDeleteStatusAsync(ownProduct.Id, ownProduct.Images[0].Id,
            fixture.IssueToken(buyerId, UserRoles.Buyer), HttpStatusCode.Forbidden);
        await AssertDeleteStatusAsync(ownProduct.Id, ownProduct.Images[0].Id, fixture.AdminAccessToken, HttpStatusCode.Forbidden);
        await AssertDeleteStatusAsync(foreignProduct.Id, foreignProduct.Images[0].Id, token, HttpStatusCode.NotFound);
        await AssertDeleteStatusAsync(ownProduct.Id, ownSecond.Images[0].Id, token, HttpStatusCode.NotFound);
        await AssertDeleteStatusAsync(int.MaxValue, ownProduct.Images[0].Id, token, HttpStatusCode.NotFound);
        await AssertDeleteStatusAsync(ownProduct.Id, int.MaxValue, token, HttpStatusCode.NotFound);

        var revokedToken = fixture.IssueToken(owner.UserId, UserRoles.Supplier);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var session = await db.AuthSessions.Where(candidate => candidate.UserId == owner.UserId)
                .OrderByDescending(candidate => candidate.CreatedAtUtc).FirstAsync();
            session.RevokedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        await AssertDeleteStatusAsync(ownProduct.Id, ownProduct.Images[0].Id, revokedToken, HttpStatusCode.Unauthorized);

        var inactive = await CreateApprovedSupplierAsync();
        var inactiveProduct = await CreateImageProductAsync(inactive.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(candidate => candidate.Id == inactive.UserId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }
        await AssertDeleteStatusAsync(inactiveProduct.Id, inactiveProduct.Images[0].Id,
            fixture.IssueToken(inactive.UserId, UserRoles.Supplier), HttpStatusCode.Unauthorized);

        var unapproved = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Pending, categoryIds: [fixture.RegistrationCategoryId]);
        var pendingProduct = await CreateImageProductAsync(unapproved.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        await AssertDeleteStatusAsync(pendingProduct.Id, pendingProduct.Images[0].Id,
            fixture.IssueToken(unapproved.UserId, UserRoles.Supplier), HttpStatusCode.Unauthorized);

        var removedRole = await CreateApprovedSupplierAsync();
        var removedRoleProduct = await CreateImageProductAsync(removedRole.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(removedRole.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True((await users.RemoveFromRoleAsync(user!, UserRoles.Supplier)).Succeeded);
        }
        await AssertDeleteStatusAsync(removedRoleProduct.Id, removedRoleProduct.Images[0].Id,
            fixture.IssueToken(removedRole.UserId, UserRoles.Supplier), HttpStatusCode.Unauthorized);

        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.NotNull(await verifyDb.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == ownProduct.Images[0].Id));
        Assert.NotNull(await verifyDb.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == foreignProduct.Images[0].Id));
    }

    [Fact]
    public async Task ConcurrentDeletionOfSameImageHasOneWinner()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        var responses = await Task.WhenAll(
            SendDeleteAsync(product.Id, product.Images[0].Id, token),
            SendDeleteAsync(product.Id, product.Images[0].Id, token));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NotFound);
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task ConcurrentApprovedImageDeletionsCannotRemovePublishedCoverSet()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Approved, ProductImageModerationStatus.Approved], ProductStatus.Published);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        var requests = await Task.WhenAll(
            SendDeleteAsync(product.Id, product.Images[0].Id, token),
            SendDeleteAsync(product.Id, product.Images[1].Id, token));
        try
        {
            Assert.Single(requests, response => response.StatusCode == HttpStatusCode.NoContent);
            Assert.Single(requests, response => response.StatusCode == HttpStatusCode.Conflict);
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var remaining = await db.Set<ProductImage>().Where(image => image.ProductId == product.Id).ToListAsync();
            Assert.Single(remaining, image => image.ModerationStatus == ProductImageModerationStatus.Approved);
        }
        finally
        {
            foreach (var response in requests) response.Dispose();
        }
    }

    [Fact]
    public async Task ConfirmedRollbackPreservesDatabaseRecordAndPhysicalFile()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        fixture.ProductImageCommitInterceptor.FailBeforeCommit();

        using var response = await SendDeleteAsync(product.Id, product.Images[0].Id, token);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.NotNull(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == product.Images[0].Id));
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey)));
    }

    [Fact]
    public async Task AmbiguousCommitConfirmedAsDeletionReturns204AndRemovesFile()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        fixture.ProductImageCommitInterceptor.FailAfterCommit();

        using var response = await SendDeleteAsync(product.Id, product.Images[0].Id, token);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == product.Images[0].Id));
        Assert.False(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey)));
    }

    [Fact]
    public async Task UnknownAmbiguousCommitReturns503AndPreservesPhysicalFile()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        fixture.ProductImageVerificationInterceptor.FailNextVerification();

        using var response = await SendDeleteAsync(product.Id, product.Images[0].Id, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Injected", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(product.Images[0].StorageKey, body, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey)));
    }

    [Fact]
    public async Task SharedStorageKeyReferencePreservesThePhysicalFile()
    {
        var supplier = await CreateApprovedSupplierAsync();
        string key;
        await using (var keyScope = fixture.Services.CreateAsyncScope())
            key = keyScope.ServiceProvider.GetRequiredService<IProductImageStorage>().GenerateStorageKey();
        var first = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft, sharedStorageKey: key);
        var second = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft, sharedStorageKey: key);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        using var response = await SendDeleteAsync(first.Id, first.Images[0].Id, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", key)));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == first.Images[0].Id));
        Assert.Equal(key, (await db.Set<ProductImage>().SingleAsync(image => image.Id == second.Images[0].Id)).StorageKey);
    }

    [Fact]
    public async Task ProductRowLockSerializesAnOverlappingUploadAndDeletion()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Pending,
                ProductImageModerationStatus.Pending, ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var bytes = CreateImage(SkiaSharp.SKEncodedImageFormat.Png, 20, 18);
        fixture.ProductImageMalwareScanner.Reset();
        var scanGate = fixture.ProductImageMalwareScanner.PauseNextScan();

        try
        {
            var upload = SendUploadAsync(product.Id, bytes, token);
            await scanGate.Reached.WaitAsync(TimeSpan.FromSeconds(10));
            using (var deleted = await SendDeleteAsync(product.Id, product.Images[0].Id, token))
                Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

            scanGate.Resume();
            using var uploaded = await upload.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var images = await db.Set<ProductImage>().Where(image => image.ProductId == product.Id)
                .OrderBy(image => image.DisplayOrder).ToListAsync();
            Assert.Equal(4, images.Count);
            Assert.Equal(new[] { 0, 1, 2, 3 }, images.Select(image => image.DisplayOrder));
            Assert.DoesNotContain(images, image => image.Id == product.Images[0].Id);
        }
        finally
        {
            scanGate.Resume();
            Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task SupplierApprovalChangeBeforeDeletionPreventsPersistence()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        await using var connection = new SqlConnection(fixture.GetTestConnectionString());
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var update = connection.CreateCommand())
        {
            update.Transaction = (SqlTransaction)transaction;
            update.CommandText = "UPDATE [dbo].[Suppliers] SET [ApprovalStatus] = @Status WHERE [Id] = @SupplierId;";
            update.Parameters.Add(new SqlParameter("@Status", System.Data.SqlDbType.Int)
            {
                Value = (int)SupplierApprovalStatus.Pending
            });
            update.Parameters.Add(new SqlParameter("@SupplierId", System.Data.SqlDbType.Int)
            {
                Value = supplier.SupplierId
            });
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }

        var supplierRead = fixture.CommandInterceptor.ObserveNextSupplierStateRead();
        var deletion = SendDeleteAsync(product.Id, product.Images[0].Id, token);
        await supplierRead.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await transaction.CommitAsync();
        using var response = await deletion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.NotNull(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == product.Images[0].Id));
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey)));
    }

    [Fact]
    public async Task PhysicalFileRemainsUntilDatabaseCommitCompletes()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var filePath = Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey);
        var gate = fixture.ProductImageCommitInterceptor.PauseNextCommit();
        try
        {
            var deletion = SendDeleteAsync(product.Id, product.Images[0].Id, token);
            await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(File.Exists(filePath));
            gate.Release.TrySetResult();
            using var response = await deletion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.False(File.Exists(filePath));
        }
        finally
        {
            gate.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task CancellationBeforeCommitRollsBackAndPreservesImageAndFile()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var filePath = Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey);
        var gate = fixture.ProductImageCommitInterceptor.PauseNextCommit();
        using var cancellation = new CancellationTokenSource();
        try
        {
            var deletion = SendDeleteAsync(product.Id, product.Images[0].Id, token, cancellation.Token);
            await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(File.Exists(filePath));
            cancellation.Cancel();
            gate.Release.TrySetResult();
            try
            {
                using var response = await deletion.WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (Exception failure) when (failure is OperationCanceledException or HttpRequestException)
            {
                // TestServer may surface client cancellation before or after the server unwinds its request.
            }
        }
        finally
        {
            gate.Release.TrySetResult();
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.NotNull(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == product.Images[0].Id));
        Assert.True(File.Exists(filePath));
    }

    [Fact]
    public async Task CancellationAfterCommitStillCleansFileAndPreservesLogicalDeletion()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var filePath = Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey);
        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        var gate = fixture.ProductImageVerificationInterceptor.PauseNextVerification();
        using var cancellation = new CancellationTokenSource();
        try
        {
            var deletion = SendDeleteAsync(product.Id, product.Images[0].Id, token, cancellation.Token);
            await gate.SessionId.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            gate.Release.TrySetResult();
            try
            {
                using var response = await deletion.WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (Exception failure) when (failure is OperationCanceledException or HttpRequestException)
            {
                // Persistence and bounded physical cleanup continue after the client abandons the request.
            }
        }
        finally
        {
            gate.Release.TrySetResult();
        }

        await WaitForImageCleanupAsync(product.Images[0].Id, filePath);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == product.Images[0].Id));
        Assert.False(File.Exists(filePath));
    }

    [Fact]
    public Task DeletionVerificationTimeoutReturns503AndPreservesTheFile() =>
        WithReadCommittedSnapshotAsync(DeletionVerificationTimeoutCoreAsync);

    private async Task DeletionVerificationTimeoutCoreAsync()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        var gate = fixture.ProductImageVerificationInterceptor.PauseNextVerification();
        try
        {
            using var response = await SendDeleteAsync(product.Id, product.Images[0].Id, token)
                .WaitAsync(TimeSpan.FromSeconds(12));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", product.Images[0].StorageKey)));
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Null(await db.Set<ProductImage>().SingleOrDefaultAsync(image => image.Id == product.Images[0].Id));
        }
        finally
        {
            gate.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task FileCleanupFailureAfterCommitStillReturnsLogical204()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId, [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var image = product.Images[0];
        var path = Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey);
        using var fileLock = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        using var response = await SendDeleteAsync(product.Id, image.Id, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(File.Exists(path));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null(await db.Set<ProductImage>().SingleOrDefaultAsync(candidate => candidate.Id == image.Id));
    }

    [Fact]
    public Task AmbiguousDeletionVerificationUsesLockingReadsWithRCSIEnabled() =>
        WithReadCommittedSnapshotAsync(AmbiguousDeletionVerificationUsesLockingReadsCoreAsync);

    private async Task AmbiguousDeletionVerificationUsesLockingReadsCoreAsync()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var verifier = fixture.Services.GetRequiredService<IProductImageDeletionVerifier>();
        ProductImageDeletionVerificationOutcome outcome;

        await using (var originalScope = fixture.Services.CreateAsyncScope())
        {
            var db = originalScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var identity = new ProductImagePersistenceIdentity(
                product.Images[0].Id, product.Id, product.Images[0].StorageKey);
            var visibleOutcome = await verifier.VerifyAsync(
                db.Database.GetDbConnection(), identity, Guid.NewGuid());
            Assert.Equal(ProductImageDeletionVerificationOutcome.NotDeleted, visibleOutcome);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var image = await db.Set<ProductImage>().SingleAsync(candidate => candidate.Id == product.Images[0].Id);
            db.Set<ProductImage>().Remove(image);
            await db.SaveChangesAsync();
            var observation = fixture.ProductImageVerificationInterceptor.ObserveNextVerification();
            var verification = verifier.VerifyAsync(db.Database.GetDbConnection(), identity, Guid.NewGuid());
            var verifierSession = await observation.SessionId.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await AssertVerificationWaitsOnDatabaseLockAsync(verifierSession);
            await transaction.CommitAsync();
            outcome = await verification.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Equal(ProductImageDeletionVerificationOutcome.Deleted, outcome);
    }

    private async Task<ImageProductFixture> CreateImageProductAsync(
        int supplierId,
        ProductImageModerationStatus[] statuses,
        ProductStatus lifecycle,
        int primaryIndex = -1,
        bool suspended = false,
        string? sharedStorageKey = null)
    {
        Assert.NotEmpty(statuses);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IProductImageStorage>();
        storage.ValidateConfiguration();
        var keys = new string[statuses.Length];
        for (var index = 0; index < keys.Length; index++)
            keys[index] = sharedStorageKey ?? storage.GenerateStorageKey();

        var product = new ProductEntity
        {
            SupplierId = supplierId,
            CategoryId = fixture.RegistrationCategoryId,
            Name = $"Synthetic Product Image deletion {Guid.NewGuid():N}",
            Description = "Synthetic Product Image deletion integration fixture.",
            Price = 10m,
            StockQuantity = 5,
            WarrantyDurationMonths = 1,
            CreatedAt = DateTime.UtcNow
        };
        foreach (var key in keys)
            Assert.True(product.TryAddImage(new ProductImage(key)));
        db.Set<ProductEntity>().Add(product);
        await db.SaveChangesAsync();

        var images = product.Images.OrderBy(image => image.DisplayOrder).ToArray();
        for (var index = 0; index < images.Length; index++)
        {
            if (statuses[index] == ProductImageModerationStatus.Approved)
                Assert.True(product.TryApproveImage(images[index].Id));
            else if (statuses[index] == ProductImageModerationStatus.Rejected)
                Assert.True(product.TryRejectImage(images[index].Id, "Synthetic rejection for deletion testing."));
        }

        if (primaryIndex >= 0)
            Assert.True(product.TrySetPrimaryImage(images[primaryIndex].Id));
        if (lifecycle is ProductStatus.Published or ProductStatus.Deactivated)
        {
            Assert.True(product.TryPublish());
            if (lifecycle == ProductStatus.Deactivated)
                Assert.True(product.TryDeactivate());
        }
        if (suspended)
            Assert.True(product.TrySuspend("Synthetic deletion-test suspension.", DateTime.UtcNow));
        await db.SaveChangesAsync();

        var sample = new byte[] { 0x49, 0x4D, 0x47, 0x30, 0x36 };
        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            if (File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", key)))
                continue;
            await using var source = new MemoryStream(sample, writable: false);
            await storage.StageAsync(key, source, sample.Length, CancellationToken.None);
            await storage.PromoteAsync(key, CancellationToken.None);
        }

        var imageFixtures = images.Select(image => new ImageFixture(
            image.Id, image.StorageKey, image.DisplayOrder, image.ModerationStatus, image.IsPrimary)).ToArray();
        return new ImageProductFixture(product.Id, product.Status, product.ModerationStatus, imageFixtures);
    }

    private async Task<HttpResponseMessage> SendDeleteAsync(
        int productId,
        int imageId,
        string? token,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete, $"/api/supplier/products/{productId}/images/{imageId}");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await fixture.Client.SendAsync(request, cancellationToken);
    }

    private async Task AssertDeleteStatusAsync(
        int productId,
        int imageId,
        string? token,
        HttpStatusCode expected)
    {
        using var response = await SendDeleteAsync(productId, imageId, token);
        Assert.Equal(expected, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(fixture.ProductImageStorageRoot, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StorageKey", body, StringComparison.OrdinalIgnoreCase);
    }

    private async Task WaitForImageCleanupAsync(int imageId, string filePath)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (File.Exists(filePath))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), timeout.Token);
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        while (await db.Set<ProductImage>().AnyAsync(image => image.Id == imageId, timeout.Token))
            await Task.Delay(TimeSpan.FromMilliseconds(25), timeout.Token);
    }

    private sealed record ImageFixture(
        int Id,
        string StorageKey,
        int DisplayOrder,
        ProductImageModerationStatus ModerationStatus,
        bool IsPrimary);

    private sealed record ImageProductFixture(
        int Id,
        ProductStatus Status,
        ProductModerationStatus ModerationStatus,
        ImageFixture[] Images);
}
