using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierIdentityDocumentReviewIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task AdminReceivesVerifiedPassedDocumentAndAppendOnlyAudit()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var image = CreateImage(SKEncodedImageFormat.Jpeg, new SKColor(20, 40, 80));
        var documentId = await CreateDocumentAsync(
            supplier.SupplierId, SupplierIdentityDocumentType.NicFront,
            SupplierIdentityDocumentScanStatus.Passed, image, "image/jpeg", promote: true);

        using var response = await GetWithTokenAsync(
            $"/api/admin/suppliers/{supplier.SupplierId}/documents/NicFront", fixture.AdminAccessToken,
            "https://integration.test");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(image, await response.Content.ReadAsByteArrayAsync());
        var contentDisposition = response.Content.Headers.ContentDisposition!;
        Assert.Equal("attachment", contentDisposition.DispositionType);
        Assert.Equal("supplier-nic-front.jpg", contentDisposition.FileNameStar);
        Assert.Equal("no-store, no-cache, max-age=0", response.Headers.CacheControl!.ToString());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("sandbox", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("same-origin", response.Headers.GetValues("Cross-Origin-Resource-Policy").Single());
        Assert.Contains("Content-Disposition", response.Headers.GetValues("Access-Control-Expose-Headers").Single());

        using var secondResponse = await GetWithTokenAsync(
            $"/api/admin/suppliers/{supplier.SupplierId}/documents/NicFront", fixture.AdminAccessToken);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var audits = await db.Set<SupplierIdentityDocumentAccessAudit>()
            .Where(row => row.SupplierId == supplier.SupplierId && row.DocumentType == SupplierIdentityDocumentType.NicFront)
            .OrderBy(row => row.Id).ToArrayAsync();
        Assert.Equal(2, audits.Length);
        Assert.All(audits, audit =>
        {
            Assert.Equal(fixture.AdminUserId, audit.AccessedByAdminId);
            Assert.Equal(DateTimeKind.Utc, audit.AccessedAtUtc.Kind);
        });
        Assert.DoesNotContain(typeof(SupplierIdentityDocumentAccessAudit).GetProperties(),
            property => property.Name.Contains("Storage", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("Path", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(SupplierIdentityDocumentScanStatus.Pending)]
    [InlineData(SupplierIdentityDocumentScanStatus.Failed)]
    public async Task PendingAndFailedDocumentsAreDeniedWithoutAudit(SupplierIdentityDocumentScanStatus status)
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var image = CreateImage(SKEncodedImageFormat.Png, new SKColor(1, 2, 3));
        await CreateDocumentAsync(supplier.SupplierId, SupplierIdentityDocumentType.NicBack, status,
            image, "image/png", promote: true);

        using var response = await GetWithTokenAsync(
            $"/api/admin/suppliers/{supplier.SupplierId}/documents/NicBack", fixture.AdminAccessToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotEqual("image/png", response.Content.Headers.ContentType?.MediaType);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Set<SupplierIdentityDocumentAccessAudit>()
            .AnyAsync(row => row.SupplierId == supplier.SupplierId));
    }

    [Fact]
    public async Task AdminCanRetrieveNicBackPng()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var image = CreateImage(SKEncodedImageFormat.Png, new SKColor(10, 90, 120));
        await CreateDocumentAsync(supplier.SupplierId, SupplierIdentityDocumentType.NicBack,
            SupplierIdentityDocumentScanStatus.Passed, image, "image/png", promote: true);

        using var response = await GetWithTokenAsync(
            $"/api/admin/suppliers/{supplier.SupplierId}/documents/NicBack", fixture.AdminAccessToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(image, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("supplier-nic-back.png", response.Content.Headers.ContentDisposition!.FileNameStar);
    }

    [Fact]
    public async Task CorruptedPassedDocumentIsDeniedWithoutAudit()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var image = CreateImage(SKEncodedImageFormat.Png, new SKColor(20, 40, 80));
        var documentId = await CreateDocumentAsync(supplier.SupplierId, SupplierIdentityDocumentType.NicBack,
            SupplierIdentityDocumentScanStatus.Passed, image, "image/png", promote: true);
        string key;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            key = await db.Set<SupplierIdentityDocument>().Where(row => row.Id == documentId)
                .Select(row => row.StorageKey).SingleAsync();
        }

        var corrupt = CreateImage(SKEncodedImageFormat.Png, new SKColor(200, 10, 40));
        await File.WriteAllBytesAsync(Path.Combine(fixture.StorageRoot, "Documents", key), corrupt);
        using var response = await GetWithTokenAsync(
            $"/api/admin/suppliers/{supplier.SupplierId}/documents/NicBack", fixture.AdminAccessToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.NotEqual(corrupt, await response.Content.ReadAsByteArrayAsync());
        await using var auditScope = fixture.Services.CreateAsyncScope();
        var auditDb = auditScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await auditDb.Set<SupplierIdentityDocumentAccessAudit>()
            .AnyAsync(row => row.SupplierId == supplier.SupplierId));
    }

    [Fact]
    public async Task AuditPersistenceFailureDeniesContent()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var image = CreateImage(SKEncodedImageFormat.Jpeg, new SKColor(30, 50, 70));
        await CreateDocumentAsync(supplier.SupplierId, SupplierIdentityDocumentType.NicFront,
            SupplierIdentityDocumentScanStatus.Passed, image, "image/jpeg", promote: true);
        fixture.CommandInterceptor.FailDocumentAuditInsertBeforeExecution();

        using var response = await GetWithTokenAsync(
            $"/api/admin/suppliers/{supplier.SupplierId}/documents/NicFront", fixture.AdminAccessToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.NotEqual(image, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, fixture.CommandInterceptor.DocumentAuditFailureCount);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Set<SupplierIdentityDocumentAccessAudit>()
            .AnyAsync(row => row.SupplierId == supplier.SupplierId));
    }

    [Fact]
    public async Task EndpointRequiresAdminAndValidDocumentOwnershipAndType()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var documentOwner = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var image = CreateImage(SKEncodedImageFormat.Jpeg, new SKColor(55, 66, 77));
        await CreateDocumentAsync(documentOwner.SupplierId, SupplierIdentityDocumentType.NicFront,
            SupplierIdentityDocumentScanStatus.Passed, image, "image/jpeg", promote: true);
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var supplierToken = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
        var path = $"/api/admin/suppliers/{supplier.SupplierId}/documents/NicFront";

        using (var anonymous = await fixture.Client.GetAsync(path))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using (var nonAdmin = await GetWithTokenAsync(path, supplierToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, nonAdmin.StatusCode);
        }

        using (var invalidType = await GetWithTokenAsync(
                   $"/api/admin/suppliers/{supplier.SupplierId}/documents/1", fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalidType.StatusCode);
        }

        using (var missingSupplier = await GetWithTokenAsync(
                   "/api/admin/suppliers/2147483647/documents/NicFront", fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, missingSupplier.StatusCode);
        }

        using (var missingDocument = await GetWithTokenAsync(
                   $"/api/admin/suppliers/{supplier.SupplierId}/documents/NicBack", fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, missingDocument.StatusCode);
        }

        using (var wrongOwner = await GetWithTokenAsync(path, fixture.AdminAccessToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, wrongOwner.StatusCode);
        }
    }

    [Fact]
    public async Task EndpointCorsUsesConfiguredOriginAndExposesDownloadHeaders()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/admin/suppliers/1/documents/NicFront");
        request.Headers.Add("Origin", "https://integration.test");
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");

        using var response = await fixture.Client.SendAsync(request);

        Assert.Equal("https://integration.test", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("GET", response.Headers.GetValues("Access-Control-Allow-Methods").Single());
        Assert.Contains("Authorization", response.Headers.GetValues("Access-Control-Allow-Headers").Single());
    }

    [Fact]
    public async Task LegacyPendingDocumentsAreReconciledOnlyFromCommittedTrustedRegistrationMetadata()
    {
        var trustedSupplier = await fixture.CreateSupplierAsync();
        var untrustedSupplier = await fixture.CreateSupplierAsync();
        var createdAt = DateTime.UtcNow;
        var operation = new SupplierRegistrationOperation
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = createdAt,
            LastActivityAtUtc = createdAt,
            Status = SupplierRegistrationOperationStatus.Committed,
            SupplierId = trustedSupplier.SupplierId
        };
        const string frontKey = "1111111111111111111111111111111111111111111111111111111111111111";
        const string backKey = "2222222222222222222222222222222222222222222222222222222222222222";
        const string frontHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string backHash = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        var front = LegacyDocument(trustedSupplier.SupplierId, SupplierIdentityDocumentType.NicFront,
            frontKey, "image/jpeg", createdAt);
        var back = LegacyDocument(trustedSupplier.SupplierId, SupplierIdentityDocumentType.NicBack,
            backKey, "image/png", createdAt);
        var untrusted = LegacyDocument(untrustedSupplier.SupplierId, SupplierIdentityDocumentType.NicFront,
            "3333333333333333333333333333333333333333333333333333333333333333", "image/jpeg", createdAt);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Set<SupplierRegistrationOperation>().Add(operation);
            db.Set<SupplierRegistrationOperationDocument>().AddRange(
                LegacyMetadata(operation.Id, SupplierIdentityDocumentType.NicFront, frontKey, frontHash, "image/jpeg", createdAt),
                LegacyMetadata(operation.Id, SupplierIdentityDocumentType.NicBack, backKey, backHash, "image/png", createdAt));
            db.Set<SupplierIdentityDocument>().AddRange(front, back, untrusted);
            await db.SaveChangesAsync();
        }

        int reconciled;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var jobs = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentScanJobRepository>();
            reconciled = await jobs.ReconcileLegacyPendingDocumentsAsync(DateTime.UtcNow, default);
        }

        Assert.Equal(2, reconciled);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var jobs = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentScanJobRepository>();
            Assert.Equal(0, await jobs.ReconcileLegacyPendingDocumentsAsync(DateTime.UtcNow, default));
        }
        await using var verifyScope = fixture.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(frontHash, (await verifyDb.Set<SupplierIdentityDocument>().SingleAsync(row => row.Id == front.Id)).ContentSha256);
        Assert.Equal(backHash, (await verifyDb.Set<SupplierIdentityDocument>().SingleAsync(row => row.Id == back.Id)).ContentSha256);
        Assert.Equal(2, await verifyDb.Set<SupplierIdentityDocumentScanJob>()
            .CountAsync(job => job.SupplierIdentityDocumentId == front.Id || job.SupplierIdentityDocumentId == back.Id));
        Assert.False(await verifyDb.Set<SupplierIdentityDocumentScanJob>()
            .AnyAsync(job => job.SupplierIdentityDocumentId == untrusted.Id));
    }

    [Fact]
    public async Task SqlServerPreventsDuplicateClaimsAndPersistsRetryAndExpiredLeaseRecovery()
    {
        var supplier = await fixture.CreateSupplierAsync();
        var image = CreateImage(SKEncodedImageFormat.Jpeg, new SKColor(80, 40, 20));
        var docId = await CreateDocumentAsync(supplier.SupplierId, SupplierIdentityDocumentType.NicFront,
            SupplierIdentityDocumentScanStatus.Pending, image, "image/jpeg", promote: false, createJob: true);
        int jobId;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            jobId = await db.Set<SupplierIdentityDocumentScanJob>()
                .Where(job => job.SupplierIdentityDocumentId == docId).Select(job => job.Id).SingleAsync();
        }

        var now = DateTime.UtcNow;
        var claimTasks = new[] { ClaimAsync(jobId, now), ClaimAsync(jobId, now) };
        var claims = await Task.WhenAll(claimTasks);
        var claimed = Assert.Single(claims, result => result.Status == SupplierIdentityDocumentScanJobClaimStatus.Claimed);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var jobs = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentScanJobRepository>();
            var failed = await jobs.RecordFailureAsync(jobId, claimed.Lease!.LeaseId, DateTime.UtcNow,
                SupplierIdentityDocumentScanJobFailureCode.ScannerUnavailable, transient: true, default);
            Assert.Equal(SupplierIdentityDocumentScanJobMutationOutcome.Updated, failed);
        }
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var job = await db.Set<SupplierIdentityDocumentScanJob>().SingleAsync(row => row.Id == jobId);
            Assert.Equal(SupplierIdentityDocumentScanJobStatus.RetryScheduled, job.Status);
            Assert.Equal(nameof(SupplierIdentityDocumentScanJobFailureCode.ScannerUnavailable), job.LastFailureCode);
            Assert.Null(job.LeaseId);
        }

        var oldNow = DateTime.UtcNow.AddHours(-1);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var job = await db.Set<SupplierIdentityDocumentScanJob>().SingleAsync(row => row.Id == jobId);
            job.NextAttemptAtUtc = oldNow;
            await db.SaveChangesAsync();
        }

        var expiredClaim = await ClaimAsync(jobId, oldNow);
        Assert.Equal(SupplierIdentityDocumentScanJobClaimStatus.Claimed, expiredClaim.Status);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var jobs = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentScanJobRepository>();
            var recovered = await jobs.RecoverExpiredLeasesAsync(DateTime.UtcNow, default);
            Assert.Equal(1, recovered.RecoveredCount);
        }
    }

    [Fact]
    public async Task CoordinatorScansAndPromotesStagedOrAlreadyPromotedRecoveryContent()
    {
        foreach (var alreadyPromoted in new[] { false, true })
        {
            var supplier = await fixture.CreateSupplierAsync();
            var image = CreateImage(SKEncodedImageFormat.Png,
                alreadyPromoted ? new SKColor(120, 80, 50) : new SKColor(50, 80, 120));
            var docId = await CreateDocumentAsync(supplier.SupplierId, SupplierIdentityDocumentType.NicBack,
                SupplierIdentityDocumentScanStatus.Pending, image, "image/png", promote: alreadyPromoted, createJob: true);
            int jobId;
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                jobId = await db.Set<SupplierIdentityDocumentScanJob>()
                    .Where(job => job.SupplierIdentityDocumentId == docId).Select(job => job.Id).SingleAsync();
            }

            SupplierIdentityDocumentScanJobLease lease;
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var jobs = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentScanJobRepository>();
                lease = (await jobs.TryClaimDueJobAsync(jobId, DateTime.UtcNow, default)).Lease!;
            }
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var coordinator = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentScanCoordinator>();
                var result = await coordinator.ProcessAsync(lease, default);
                Assert.Equal(SupplierIdentityDocumentScanCoordinatorOutcome.Completed, result.Outcome);
            }

            await using var verifyScope = fixture.Services.CreateAsyncScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(SupplierIdentityDocumentScanStatus.Passed,
                (await verifyDb.Set<SupplierIdentityDocument>().SingleAsync(document => document.Id == docId)).ScanStatus);
            Assert.Equal(SupplierIdentityDocumentScanJobStatus.Completed,
                (await verifyDb.Set<SupplierIdentityDocumentScanJob>().SingleAsync(job => job.Id == jobId)).Status);
        }
    }

    private async Task<int> CreateDocumentAsync(
        int supplierId,
        SupplierIdentityDocumentType type,
        SupplierIdentityDocumentScanStatus status,
        byte[] content,
        string contentType,
        bool promote,
        bool createJob = false)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var storage = services.GetRequiredService<ISupplierIdentityDocumentStorage>();
        var key = storage.GenerateStorageKey();
        using (var source = new MemoryStream(content, writable: false))
        {
            await storage.StageAsync(key, source, default);
        }

        if (promote)
        {
            await storage.PromoteAsync(key, default);
        }

        var now = DateTime.UtcNow;
        var document = new SupplierIdentityDocument
        {
            SupplierId = supplierId,
            DocumentType = type,
            StorageKey = key,
            DetectedContentType = contentType,
            SizeBytes = content.Length,
            ContentSha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(),
            UploadedAtUtc = now,
            ScanStatus = status
        };
        var db = services.GetRequiredService<ApplicationDbContext>();
        db.Set<SupplierIdentityDocument>().Add(document);
        await db.SaveChangesAsync();
        if (createJob)
        {
            db.Set<SupplierIdentityDocumentScanJob>().Add(new SupplierIdentityDocumentScanJob
            {
                SupplierIdentityDocumentId = document.Id,
                NextAttemptAtUtc = now.AddMinutes(-1)
            });
            await db.SaveChangesAsync();
        }

        return document.Id;
    }

    private async Task<SupplierIdentityDocumentScanJobClaimResult> ClaimAsync(int jobId, DateTime nowUtc)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var jobs = scope.ServiceProvider.GetRequiredService<ISupplierIdentityDocumentScanJobRepository>();
        return await jobs.TryClaimDueJobAsync(jobId, nowUtc, default);
    }

    private Task<HttpResponseMessage> GetWithTokenAsync(string path, string token, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return fixture.Client.SendAsync(request);
    }

    private static SupplierIdentityDocument LegacyDocument(
        int supplierId, SupplierIdentityDocumentType type, string key, string contentType, DateTime uploadedAtUtc)
        => new()
        {
            SupplierId = supplierId,
            DocumentType = type,
            StorageKey = key,
            DetectedContentType = contentType,
            SizeBytes = 100,
            UploadedAtUtc = uploadedAtUtc,
            ContentSha256 = null,
            ScanStatus = SupplierIdentityDocumentScanStatus.Pending
        };

    private static SupplierRegistrationOperationDocument LegacyMetadata(
        Guid operationId, SupplierIdentityDocumentType type, string key, string hash,
        string contentType, DateTime completedAtUtc)
        => new()
        {
            OperationId = operationId,
            DocumentType = type,
            StorageKey = key,
            ContentLengthBytes = 100,
            ContentSha256 = hash,
            DetectedContentType = contentType,
            CompletedAtUtc = completedAtUtc
        };

    private static byte[] CreateImage(SKEncodedImageFormat format, SKColor color)
    {
        using var bitmap = new SKBitmap(32, 24);
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                bitmap.SetPixel(x, y, color);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }
}
