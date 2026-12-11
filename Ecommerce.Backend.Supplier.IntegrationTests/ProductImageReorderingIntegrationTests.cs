using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductImageUploadIntegrationTests
{
    [Fact]
    public async Task CompleteImageSetReordersAtomicallyAndPreservesMetadataAndPhysicalBytes()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Approved, ProductImageModerationStatus.Pending, ProductImageModerationStatus.Rejected],
            ProductStatus.Draft,
            primaryIndex: 0);
        var requested = new[] { product.Images[2].Id, product.Images[0].Id, product.Images[1].Id };
        var files = product.Images.ToDictionary(image => image.Id,
            image => File.ReadAllBytes(Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey)));
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        fixture.ProductImageMalwareScanner.Reset(ProductImageMalwareVerdict.Unavailable);

        try
        {
            using var response = await SendReorderAsync(product.Id, new { imageIds = requested }, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
            var json = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("storageKey", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(fixture.ProductImageStorageRoot, json, StringComparison.OrdinalIgnoreCase);
            var imagesResponse = await response.Content.ReadFromJsonAsync<SupplierProductImageResponse[]>();
            Assert.NotNull(imagesResponse);
            Assert.Equal(requested, imagesResponse.Select(image => image.Id));
            Assert.Equal(new[] { 0, 1, 2 }, imagesResponse.Select(image => image.DisplayOrder));
            Assert.All(imagesResponse, image => Assert.Null(image.ImageUrl));
            Assert.Empty(fixture.ProductImageMalwareScanner.ScannedContents);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var persistedProduct = await db.Set<ProductEntity>().Include(item => item.Images)
                .SingleAsync(item => item.Id == product.Id);
            var persisted = persistedProduct.Images.OrderBy(image => image.DisplayOrder).ToArray();
            Assert.Equal(requested, persisted.Select(image => image.Id));
            Assert.Equal(product.Status, persistedProduct.Status);
            Assert.Equal(product.ModerationStatus, persistedProduct.ModerationStatus);
            Assert.Equal(ProductImageModerationStatus.Approved,
                persisted.Single(image => image.Id == product.Images[0].Id).ModerationStatus);
            Assert.True(persisted.Single(image => image.Id == product.Images[0].Id).IsPrimary);
            Assert.Equal(ProductImageModerationStatus.Rejected,
                persisted.Single(image => image.Id == product.Images[2].Id).ModerationStatus);
            Assert.Equal("Synthetic rejection for deletion testing.",
                persisted.Single(image => image.Id == product.Images[2].Id).RejectionReason);
            foreach (var image in persisted)
            {
                Assert.Equal(files[image.Id], await File.ReadAllBytesAsync(
                    Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey)));
            }
        }
        finally
        {
            fixture.ProductImageMalwareScanner.Reset();
            foreach (var bytes in files.Values) Array.Clear(bytes);
        }
    }

    [Fact]
    public async Task EmptyProductAcceptsEmptyNoOpAndExistingProductRejectsEmptyList()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var emptyProductId = await CreateProductAsync(supplier.SupplierId);
        var populated = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var single = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Approved], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);

        using (var empty = await SendReorderAsync(emptyProductId, new { imageIds = Array.Empty<int>() }, token))
        {
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
            Assert.Empty(await empty.Content.ReadFromJsonAsync<SupplierProductImageResponse[]>() ?? []);
        }

        using var rejected = await SendReorderAsync(populated.Id, new { imageIds = Array.Empty<int>() }, token);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        await AssertStoredOrderAsync(populated.Id, populated.Images.Select(image => image.Id).ToArray());

        using var singleNoOp = await SendReorderAsync(single.Id,
            new { imageIds = new[] { single.Images[0].Id } }, token);
        Assert.Equal(HttpStatusCode.OK, singleNoOp.StatusCode);
        await AssertStoredOrderAsync(single.Id, new[] { single.Images[0].Id });
    }

    [Fact]
    public async Task MalformedAndStaleImageCollectionsAreDistinguishedAndDoNotChangeState()
    {
        var owner = await CreateApprovedSupplierAsync();
        var otherOwner = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(owner.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved], ProductStatus.Draft);
        var otherProduct = await CreateImageProductAsync(owner.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var otherSupplierProduct = await CreateImageProductAsync(otherOwner.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(owner.UserId, UserRoles.Supplier);
        var ids = product.Images.Select(image => image.Id).ToArray();

        var malformedBodies = new[]
        {
            "{}",
            "{\"imageIds\":null}",
            "{\"imageIds\":[" + ids[0] + "," + ids[0] + "]}",
            "{\"imageIds\":[0," + ids[1] + "]}",
            "{\"imageIds\":[-1," + ids[1] + "]}",
            "{\"imageIds\":[1,2,3,4,5,6]}",
            "{\"imageIds\":[" + ids[0] + "," + ids[1] + "],\"supplierId\":1,\"storageKey\":\"secret\",\"isPrimary\":true,\"displayOrder\":0}",
            "{\"imageIds\":\"not-an-array\"}",
            "null",
            "{"
        };
        foreach (var body in malformedBodies)
        {
            using var bad = await SendRawReorderAsync(product.Id, body, token);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        using (var wrongContentType = await SendRawReorderAsync(product.Id,
                   "imageIds=" + ids[0], token, "text/plain"))
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongContentType.StatusCode);

        var mismatchBodies = new[]
        {
            new { imageIds = new[] { ids[0] } },
            new { imageIds = new[] { ids[0], int.MaxValue } },
            new { imageIds = new[] { ids[0], otherProduct.Images[0].Id } },
            new { imageIds = new[] { ids[0], otherSupplierProduct.Images[0].Id } }
        };
        foreach (var body in mismatchBodies)
        {
            using var conflict = await SendReorderAsync(product.Id, body, token);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            var bodyText = await conflict.Content.ReadAsStringAsync();
            using var problem = JsonDocument.Parse(bodyText);
            Assert.Equal("ProductImageOrderConflict", problem.RootElement.GetProperty("code").GetString());
            Assert.Equal("The Product image collection or state changed.",
                problem.RootElement.GetProperty("title").GetString());
        }

        await AssertStoredOrderAsync(product.Id, ids);
    }

    [Fact]
    public async Task AuthorizationOwnershipLifecycleAndPublicCoverRulesAreEnforced()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var foreignSupplier = await CreateApprovedSupplierAsync();
        var own = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Approved, ProductImageModerationStatus.Approved], ProductStatus.Published,
            primaryIndex: 0);
        var foreign = await CreateImageProductAsync(foreignSupplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var suspended = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft, suspended: true);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var ids = own.Images.Select(image => image.Id).ToArray();

        using (var anonymous = await SendReorderAsync(own.Id, new { imageIds = ids }, null))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var wrongRole = await SendReorderAsync(own.Id, new { imageIds = ids }, fixture.AdminAccessToken))
            Assert.Equal(HttpStatusCode.Forbidden, wrongRole.StatusCode);
        using (var invalidJwt = await SendReorderAsync(own.Id, new { imageIds = ids }, "not-a-jwt"))
            Assert.Equal(HttpStatusCode.Unauthorized, invalidJwt.StatusCode);
        using (var foreignProduct = await SendReorderAsync(foreign.Id,
                   new { imageIds = new[] { foreign.Images[0].Id } }, token))
            Assert.Equal(HttpStatusCode.NotFound, foreignProduct.StatusCode);
        using (var missingProduct = await SendReorderAsync(int.MaxValue, new { imageIds = ids }, token))
            Assert.Equal(HttpStatusCode.NotFound, missingProduct.StatusCode);
        using (var suspendedResponse = await SendReorderAsync(suspended.Id,
                   new { imageIds = suspended.Images.Select(image => image.Id).ToArray() }, token))
            Assert.Equal(HttpStatusCode.Conflict, suspendedResponse.StatusCode);

        var requested = new[] { ids[1], ids[0] };
        using (var reordered = await SendReorderAsync(own.Id, new { imageIds = requested }, token))
            Assert.Equal(HttpStatusCode.OK, reordered.StatusCode);
        using var publicDetail = await fixture.Client.GetAsync($"/api/products/{own.Id}");
        Assert.Equal(HttpStatusCode.OK, publicDetail.StatusCode);
        var detail = await publicDetail.Content.ReadFromJsonAsync<ProductDetailResponse>();
        Assert.NotNull(detail);
        Assert.Equal(ids[0], Assert.Single(detail.Images, image => image.IsCoverImage).Id);
        await AssertStoredOrderAsync(own.Id, requested);

        var fallback = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Approved, ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved],
            ProductStatus.Published);
        var fallbackOrder = new[] { fallback.Images[1].Id, fallback.Images[2].Id, fallback.Images[0].Id };
        using (var fallbackReorder = await SendReorderAsync(
                   fallback.Id, new { imageIds = fallbackOrder }, token))
            Assert.Equal(HttpStatusCode.OK, fallbackReorder.StatusCode);
        using var fallbackDetailResponse = await fixture.Client.GetAsync($"/api/products/{fallback.Id}");
        Assert.Equal(HttpStatusCode.OK, fallbackDetailResponse.StatusCode);
        var fallbackDetail = await fallbackDetailResponse.Content.ReadFromJsonAsync<ProductDetailResponse>();
        Assert.NotNull(fallbackDetail);
        Assert.Equal(fallback.Images[2].Id,
            Assert.Single(fallbackDetail.Images, image => image.IsCoverImage).Id);
    }

    [Fact]
    public async Task AmbiguousCommitIsVerifiedAndConfirmedRollbackIsNotReportedAsSuccess()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var previous = product.Images.Select(image => image.Id).ToArray();
        var desired = previous.Reverse().ToArray();
        var failuresBefore = fixture.ProductImageCommitInterceptor.FailureCount;
        fixture.ProductImageCommitInterceptor.FailAfterCommit();

        using (var confirmed = await SendReorderAsync(product.Id, new { imageIds = desired }, token))
        {
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
            Assert.Equal(desired, (await confirmed.Content.ReadFromJsonAsync<SupplierProductImageResponse[]>())!
                .Select(image => image.Id));
        }

        Assert.Equal(failuresBefore + 1, fixture.ProductImageCommitInterceptor.FailureCount);
        await AssertStoredOrderAsync(product.Id, desired);

        fixture.ProductImageCommitInterceptor.FailBeforeCommit();
        using var rolledBack = await SendReorderAsync(product.Id, new { imageIds = previous }, token);
        Assert.Equal(HttpStatusCode.InternalServerError, rolledBack.StatusCode);
        await AssertStoredOrderAsync(product.Id, desired);

        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        fixture.ProductImageVerificationInterceptor.FailNextVerification();
        using var unknown = await SendReorderAsync(product.Id, new { imageIds = previous }, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unknown.StatusCode);
        Assert.Contains("retrieve the Product details", await unknown.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);
        await AssertStoredOrderAsync(product.Id, previous);
    }

    [Fact]
    public async Task ExpiredRevokedInactivePendingAndRemovedRoleCredentialsCannotReorder()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var imageIds = product.Images.Select(image => image.Id).ToArray();

        using (var expired = await SendReorderAsync(product.Id, new { imageIds },
                   fixture.IssueExpiredToken(supplier.UserId, UserRoles.Supplier)))
            Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);

        var revokedToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var revokedSessionId = Guid.Parse(new JwtSecurityTokenHandler().ReadJwtToken(revokedToken)
            .Claims.Single(claim => claim.Type == JwtOptions.SessionClaimType).Value);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var session = await db.AuthSessions.SingleAsync(item => item.Id == revokedSessionId);
            session.RevokedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        using (var revoked = await SendReorderAsync(product.Id, new { imageIds }, revokedToken))
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

        var inactive = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, isActive: false,
            categoryIds: [fixture.RegistrationCategoryId]);
        var inactiveProduct = await CreateImageProductAsync(inactive.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        using (var inactiveResponse = await SendReorderAsync(inactiveProduct.Id,
                   new { imageIds = inactiveProduct.Images.Select(image => image.Id).ToArray() },
                   fixture.IssueToken(inactive.UserId, UserRoles.Supplier)))
            Assert.Equal(HttpStatusCode.Unauthorized, inactiveResponse.StatusCode);

        var pending = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending,
            categoryIds: [fixture.RegistrationCategoryId]);
        var pendingProduct = await CreateImageProductAsync(pending.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        using (var pendingResponse = await SendReorderAsync(pendingProduct.Id,
                   new { imageIds = pendingProduct.Images.Select(image => image.Id).ToArray() },
                   fixture.IssueToken(pending.UserId, UserRoles.Supplier)))
            Assert.Equal(HttpStatusCode.Unauthorized, pendingResponse.StatusCode);

        var removedRole = await CreateApprovedSupplierAsync();
        var removedRoleProduct = await CreateImageProductAsync(removedRole.SupplierId,
            [ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var removedRoleToken = fixture.IssueToken(removedRole.UserId, UserRoles.Supplier);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var membership = await db.UserRoles.SingleAsync(item => item.UserId == removedRole.UserId);
            db.UserRoles.Remove(membership);
            await db.SaveChangesAsync();
        }
        using var removed = await SendReorderAsync(removedRoleProduct.Id,
            new { imageIds = removedRoleProduct.Images.Select(image => image.Id).ToArray() }, removedRoleToken);
        Assert.Equal(HttpStatusCode.Unauthorized, removed.StatusCode);
    }

    [Fact]
    public async Task CancellationDuringCommitDoesNotClaimSuccessOrLoseOrderingConsistency()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var previous = product.Images.Select(image => image.Id).ToArray();
        var desired = previous.Reverse().ToArray();
        var gate = fixture.ProductImageCommitInterceptor.PauseNextCommit();
        using var cancellation = new CancellationTokenSource();
        var request = SendReorderAsync(product.Id, new { imageIds = desired }, token, cancellation.Token);

        try
        {
            await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await request);
        }
        finally
        {
            gate.Release.TrySetResult();
        }

        await AssertStoredOrderAsync(product.Id, previous);
    }

    [Fact]
    public async Task AccountSupplierApprovalAndProductSuspensionRacesFailBeforePersistingTheOrder()
    {
        var accountSupplier = await CreateApprovedSupplierAsync();
        var accountProduct = await CreateImageProductAsync(accountSupplier.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved], ProductStatus.Draft);
        var accountOrder = accountProduct.Images.Select(image => image.Id).ToArray();
        var accountToken = fixture.IssueToken(accountSupplier.UserId, UserRoles.Supplier);
        var accountPause = fixture.CommandInterceptor.PauseNextProductImageReorderLock(
            "ProductImageReorderAccountLock");
        var accountRequest = SendReorderAsync(accountProduct.Id,
            new { imageIds = accountOrder.Reverse().ToArray() }, accountToken);
        try
        {
            await accountPause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(item => item.Id == accountSupplier.UserId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }
        finally
        {
            accountPause.Release.TrySetResult();
            await DrainAsync(accountRequest);
        }
        using (var response = await accountRequest.WaitAsync(TimeSpan.FromSeconds(20)))
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertStoredOrderAsync(accountProduct.Id, accountOrder);

        var approvalSupplier = await CreateApprovedSupplierAsync();
        var approvalProduct = await CreateImageProductAsync(approvalSupplier.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved], ProductStatus.Draft);
        var approvalOrder = approvalProduct.Images.Select(image => image.Id).ToArray();
        var approvalToken = fixture.IssueToken(approvalSupplier.UserId, UserRoles.Supplier);
        var approvalPause = fixture.CommandInterceptor.PauseNextProductImageReorderLock(
            "ProductImageReorderSupplierLock");
        var approvalRequest = SendReorderAsync(approvalProduct.Id,
            new { imageIds = approvalOrder.Reverse().ToArray() }, approvalToken);
        try
        {
            await approvalPause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [dbo].[Suppliers]
                SET [ApprovalStatus] = {(int)SupplierApprovalStatus.Rejected},
                    [RejectionReason] = {"Synthetic approval race test."}
                WHERE [Id] = {approvalSupplier.SupplierId}
                """);
        }
        finally
        {
            approvalPause.Release.TrySetResult();
            await DrainAsync(approvalRequest);
        }
        using (var response = await approvalRequest.WaitAsync(TimeSpan.FromSeconds(20)))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertStoredOrderAsync(approvalProduct.Id, approvalOrder);

        var productSupplier = await CreateApprovedSupplierAsync();
        var suspendedProduct = await CreateImageProductAsync(productSupplier.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved], ProductStatus.Draft);
        var productOrder = suspendedProduct.Images.Select(image => image.Id).ToArray();
        var productToken = fixture.IssueToken(productSupplier.UserId, UserRoles.Supplier);
        var productPause = fixture.CommandInterceptor.PauseNextProductImageReorderLock(
            "ProductImageReorderProductLock");
        var productRequest = SendReorderAsync(suspendedProduct.Id,
            new { imageIds = productOrder.Reverse().ToArray() }, productToken);
        try
        {
            await productPause.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var persisted = await db.Set<ProductEntity>().SingleAsync(item => item.Id == suspendedProduct.Id);
            Assert.True(persisted.TrySuspend("Synthetic suspension race test.", DateTime.UtcNow));
            await db.SaveChangesAsync();
        }
        finally
        {
            productPause.Release.TrySetResult();
            await DrainAsync(productRequest);
        }
        using (var response = await productRequest.WaitAsync(TimeSpan.FromSeconds(20)))
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await AssertStoredOrderAsync(suspendedProduct.Id, productOrder);
    }

    [Theory]
    [InlineData(ProductStatus.Draft, ProductImageModerationStatus.Pending, ProductImageModerationStatus.Rejected)]
    [InlineData(ProductStatus.Published, ProductImageModerationStatus.Approved, ProductImageModerationStatus.Pending)]
    [InlineData(ProductStatus.Deactivated, ProductImageModerationStatus.Approved, ProductImageModerationStatus.Rejected)]
    public async Task DraftPublishedAndDeactivatedProductsCanBeReorderedWithoutLifecycleOrModerationChanges(
        ProductStatus lifecycle,
        ProductImageModerationStatus firstState,
        ProductImageModerationStatus secondState)
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId, [firstState, secondState], lifecycle);
        var beforeModeration = product.ModerationStatus;
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var order = product.Images.Select(image => image.Id).Reverse().ToArray();

        using var response = await SendReorderAsync(product.Id, new { imageIds = order }, token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertStoredOrderAsync(product.Id, order);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persisted = await db.Set<ProductEntity>().Include(item => item.Images)
            .SingleAsync(item => item.Id == product.Id);
        Assert.Equal(lifecycle, persisted.Status);
        Assert.Equal(beforeModeration, persisted.ModerationStatus);
        Assert.Equal(product.Images.ToDictionary(image => image.Id, image => image.ModerationStatus),
            persisted.Images.ToDictionary(image => image.Id, image => image.ModerationStatus));
    }

    [Fact]
    public async Task ConcurrentCompleteReordersSerializeAndTheLaterRequestHasAValidCompleteOrder()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Approved, ProductImageModerationStatus.Rejected],
            ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var firstOrder = product.Images.Select(image => image.Id).Reverse().ToArray();
        var secondOrder = product.Images.Select(image => image.Id).ToArray();
        var gate = fixture.ProductImageCommitInterceptor.PauseNextCommit();

        var first = SendReorderAsync(product.Id, new { imageIds = firstOrder }, token);
        Task<HttpResponseMessage>? second = null;
        try
        {
            await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            second = SendReorderAsync(product.Id, new { imageIds = secondOrder }, token);
            gate.Release.TrySetResult();

            using var firstResponse = await first.WaitAsync(TimeSpan.FromSeconds(20));
            using var secondResponse = await second.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
            await AssertStoredOrderAsync(product.Id, secondOrder);
        }
        finally
        {
            gate.Release.TrySetResult();
            await DrainAsync(first);
            await DrainAsync(second);
        }
    }

    [Fact]
    public async Task ConcurrentUploadAndDeleteDoNotRestoreImagesOrCreateOrderGaps()
    {
        var supplier = await CreateApprovedSupplierAsync();
        var product = await CreateImageProductAsync(supplier.SupplierId,
            [ProductImageModerationStatus.Pending, ProductImageModerationStatus.Pending], ProductStatus.Draft);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var initialOrder = product.Images.Select(image => image.Id).Reverse().ToArray();
        fixture.ProductImageMalwareScanner.Reset();
        var uploadBytes = CreateImage(SkiaSharp.SKEncodedImageFormat.Png, 20, 20);
        var uploadGate = fixture.ProductImageCommitInterceptor.PauseNextCommit();
        Task<HttpResponseMessage>? uploadTask = null;
        Task<HttpResponseMessage>? staleUploadReorderTask = null;
        try
        {
            uploadTask = SendUploadAsync(product.Id, uploadBytes, token);
            await uploadGate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            staleUploadReorderTask = SendReorderAsync(product.Id,
                new { imageIds = initialOrder }, token);
            uploadGate.Release.TrySetResult();

            using var uploaded = await uploadTask.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
            using var staleUploadReorder = await staleUploadReorderTask.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(HttpStatusCode.Conflict, staleUploadReorder.StatusCode);

            var idsAfterUpload = await GetStoredIdsAsync(product.Id);
            Assert.Equal(3, idsAfterUpload.Length);
            Assert.Equal(new[] { 0, 1, 2 }, await GetStoredDisplayOrdersAsync(product.Id));

            var deletionId = idsAfterUpload[1];
            var deletionGate = fixture.ProductImageCommitInterceptor.PauseNextCommit();
            var deleteTask = SendDeleteAsync(product.Id, deletionId, token);
            Task<HttpResponseMessage>? staleDeleteReorderTask = null;
            try
            {
                await deletionGate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
                staleDeleteReorderTask = SendReorderAsync(product.Id,
                    new { imageIds = idsAfterUpload.Reverse().ToArray() }, token);
                deletionGate.Release.TrySetResult();

                using var deleted = await deleteTask.WaitAsync(TimeSpan.FromSeconds(20));
                Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
                using var staleDeleteReorder = await staleDeleteReorderTask.WaitAsync(TimeSpan.FromSeconds(20));
                Assert.Equal(HttpStatusCode.Conflict, staleDeleteReorder.StatusCode);
                var finalIds = await GetStoredIdsAsync(product.Id);
                Assert.DoesNotContain(deletionId, finalIds);
                Assert.Equal(2, finalIds.Length);
                Assert.Equal(new[] { 0, 1 }, await GetStoredDisplayOrdersAsync(product.Id));
            }
            finally
            {
                deletionGate.Release.TrySetResult();
                await DrainAsync(staleDeleteReorderTask);
                await DrainAsync(deleteTask);
            }
        }
        finally
        {
            uploadGate.Release.TrySetResult();
            await DrainAsync(uploadTask);
            await DrainAsync(staleUploadReorderTask);
            fixture.ProductImageMalwareScanner.Reset();
            Array.Clear(uploadBytes);
        }
    }

    private async Task<HttpResponseMessage> SendReorderAsync(
        int productId, object body, string? token, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put,
            $"/api/supplier/products/{productId}/images/order")
        {
            Content = JsonContent.Create(body)
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendRawReorderAsync(
        int productId, string body, string? token, string contentType = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Put,
            $"/api/supplier/products/{productId}/images/order")
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task AssertStoredOrderAsync(int productId, IReadOnlyList<int> expectedIds)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var images = await db.Set<ProductImage>().Where(image => image.ProductId == productId)
            .OrderBy(image => image.DisplayOrder).ThenBy(image => image.Id).ToListAsync();
        Assert.Equal(expectedIds, images.Select(image => image.Id));
        Assert.Equal(Enumerable.Range(0, images.Count), images.Select(image => image.DisplayOrder));
    }

    private async Task<int[]> GetStoredIdsAsync(int productId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<ProductImage>().Where(image => image.ProductId == productId)
            .OrderBy(image => image.DisplayOrder).ThenBy(image => image.Id)
            .Select(image => image.Id).ToArrayAsync();
    }

    private async Task<int[]> GetStoredDisplayOrdersAsync(int productId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<ProductImage>().Where(image => image.ProductId == productId)
            .OrderBy(image => image.DisplayOrder).ThenBy(image => image.Id)
            .Select(image => image.DisplayOrder).ToArrayAsync();
    }

    private static async Task DrainAsync(Task<HttpResponseMessage>? request)
    {
        if (request is null) return;
        try
        {
            (await request.WaitAsync(TimeSpan.FromSeconds(20))).Dispose();
        }
        catch
        {
            // Preserve the original test failure while still draining pending HTTP requests.
        }
    }
}
