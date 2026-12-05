using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductImageUploadIntegrationTests
{
    [Fact]
    public Task SerializableVerificationWaitsForUnresolvedTransactionsWhenRCSIIsEnabled() =>
        WithReadCommittedSnapshotAsync(SerializableVerificationWaitsForUnresolvedTransactionsCoreAsync);

    private async Task SerializableVerificationWaitsForUnresolvedTransactionsCoreAsync()
    {
        var productId = await CreateProductAsync();
        var verifier = fixture.Services.GetRequiredService<IProductImagePersistenceVerifier>();
        var storage = fixture.Services.GetRequiredService<IProductImageStorage>();

        var committedKey = await CreatePromotedFileAsync(storage);
        ProductImagePersistenceVerificationOutcome committedOutcome;
        await using (var originalScope = fixture.Services.CreateAsyncScope())
        {
            var originalDb = originalScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var originalTransaction = await originalDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var identity = await InsertUncommittedImageAsync(originalDb, productId, committedKey);
            var observation = fixture.ProductImageVerificationInterceptor.ObserveNextVerification();
            var verification = verifier.VerifyAsync(originalDb.Database.GetDbConnection(), identity, Guid.NewGuid());

            var sessionId = await observation.SessionId.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await AssertVerificationWaitsOnDatabaseLockAsync(sessionId);
            await originalTransaction.CommitAsync();
            committedOutcome = await verification.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Equal(ProductImagePersistenceVerificationOutcome.Committed, committedOutcome);
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", committedKey)));

        var unrelatedKey = await CreatePromotedFileAsync(storage);
        var rolledBackKey = await CreatePromotedFileAsync(storage);
        ProductImagePersistenceVerificationOutcome rolledBackOutcome;
        ProductImagePersistenceIdentity rolledBackIdentity;
        DbConnection originalConnection;
        await using (var originalScope = fixture.Services.CreateAsyncScope())
        {
            var originalDb = originalScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            originalConnection = originalDb.Database.GetDbConnection();
            await using var originalTransaction = await originalDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            rolledBackIdentity = await InsertUncommittedImageAsync(originalDb, productId, rolledBackKey);
            var observation = fixture.ProductImageVerificationInterceptor.ObserveNextVerification();
            var verification = verifier.VerifyAsync(originalConnection, rolledBackIdentity, Guid.NewGuid());

            var sessionId = await observation.SessionId.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await AssertVerificationWaitsOnDatabaseLockAsync(sessionId);
            await originalTransaction.RollbackAsync();
            rolledBackOutcome = await verification.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Equal(ProductImagePersistenceVerificationOutcome.NotCommitted, rolledBackOutcome);
        await storage.DeleteFinalAsync(rolledBackKey, CancellationToken.None);
        Assert.False(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", rolledBackKey)));
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", unrelatedKey)));

        var timedOutKey = await CreatePromotedFileAsync(storage);
        ProductImagePersistenceIdentity timedOutIdentity;
        ProductImagePersistenceVerificationOutcome timedOutOutcome;
        await using (var originalScope = fixture.Services.CreateAsyncScope())
        {
            var originalDb = originalScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using var originalTransaction = await originalDb.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            timedOutIdentity = await InsertUncommittedImageAsync(originalDb, productId, timedOutKey);
            var observation = fixture.ProductImageVerificationInterceptor.ObserveNextVerification();
            var verification = verifier.VerifyAsync(
                originalDb.Database.GetDbConnection(), timedOutIdentity, Guid.NewGuid());

            var sessionId = await observation.SessionId.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await AssertVerificationWaitsOnDatabaseLockAsync(sessionId);
            timedOutOutcome = await verification.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", timedOutKey)));

            await originalTransaction.RollbackAsync();
        }

        Assert.Equal(ProductImagePersistenceVerificationOutcome.Unknown, timedOutOutcome);
        var afterRollback = await verifier.VerifyAsync(
            originalConnection, timedOutIdentity, Guid.NewGuid());
        Assert.Equal(ProductImagePersistenceVerificationOutcome.NotCommitted, afterRollback);
        await storage.DeleteFinalAsync(timedOutKey, CancellationToken.None);
        Assert.False(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", timedOutKey)));
        Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", unrelatedKey)));
    }

    [Fact]
    public Task VerificationTimeoutReturns503AndPreservesTheCommittedFile() =>
        WithReadCommittedSnapshotAsync(VerificationTimeoutReturns503AndPreservesTheCommittedFileCoreAsync);

    private async Task VerificationTimeoutReturns503AndPreservesTheCommittedFileCoreAsync()
    {
        var (userId, productId) = await CreateOwnedProductAsync();
        var token = fixture.IssueToken(userId, UserRoles.Supplier);
        var bytes = CreateImage(SKEncodedImageFormat.Png, 20, 20);
        fixture.ProductImageMalwareScanner.Reset();
        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        var gate = fixture.ProductImageVerificationInterceptor.PauseNextVerification();

        try
        {
            using var request = CreateUploadRequest(productId, token, bytes);
            using var response = await fixture.Client.SendAsync(request).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Injected", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(fixture.ProductImageStorageRoot, body, StringComparison.OrdinalIgnoreCase);

            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var image = await db.Set<ProductImage>().SingleAsync(candidate => candidate.ProductId == productId);
            Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey)));
            Assert.Empty(Directory.GetFiles(Path.Combine(fixture.ProductImageStorageRoot, "Staging")));
        }
        finally
        {
            gate.Release.TrySetResult();
            Array.Clear(bytes);
        }
    }

    [Fact]
    public Task RequestCancellationDuringAmbiguousVerificationDoesNotDeleteCommittedImage() =>
        WithReadCommittedSnapshotAsync(RequestCancellationDuringAmbiguousVerificationDoesNotDeleteCommittedImageCoreAsync);

    private async Task RequestCancellationDuringAmbiguousVerificationDoesNotDeleteCommittedImageCoreAsync()
    {
        var (userId, productId) = await CreateOwnedProductAsync();
        var token = fixture.IssueToken(userId, UserRoles.Supplier);
        var bytes = CreateImage(SKEncodedImageFormat.Png, 22, 18);
        fixture.ProductImageMalwareScanner.Reset();
        fixture.ProductImageCommitInterceptor.FailAfterCommit();
        var gate = fixture.ProductImageVerificationInterceptor.PauseNextVerification();

        try
        {
            using var request = CreateUploadRequest(productId, token, bytes);
            using var cancellation = new CancellationTokenSource();
            var sending = fixture.Client.SendAsync(request, cancellation.Token);
            await gate.SessionId.Task.WaitAsync(TimeSpan.FromSeconds(15));
            cancellation.Cancel();
            gate.Release.TrySetResult();

            try
            {
                using var response = await sending.WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (OperationCanceledException)
            {
                // The client canceled after commit; the server still completes independent verification and cleanup.
            }
            catch (HttpRequestException)
            {
                // TestServer may surface the canceled response write after the server has finished persistence.
            }

            await WaitForStagingCleanupAsync();
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var image = await db.Set<ProductImage>().SingleAsync(candidate => candidate.ProductId == productId);
            Assert.True(File.Exists(Path.Combine(fixture.ProductImageStorageRoot, "Images", image.StorageKey)));
            Assert.Equal(ProductImageModerationStatus.Pending, image.ModerationStatus);
        }
        finally
        {
            gate.Release.TrySetResult();
            Array.Clear(bytes);
        }
    }

    private async Task<int> CreateProductAsync()
    {
        var supplier = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Approved,
            categoryIds: [fixture.RegistrationCategoryId]);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new ProductEntity
        {
            SupplierId = supplier.SupplierId,
            CategoryId = fixture.RegistrationCategoryId,
            Name = $"Persistence verification product {Guid.NewGuid():N}",
            Description = "Synthetic Product Image persistence verification fixture.",
            Price = 10m,
            StockQuantity = 2,
            WarrantyDurationMonths = 1,
            CreatedAt = DateTime.UtcNow
        };
        db.Set<ProductEntity>().Add(product);
        await db.SaveChangesAsync();
        return product.Id;
    }

    private async Task<(Guid UserId, int ProductId)> CreateOwnedProductAsync()
    {
        var supplier = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Approved,
            categoryIds: [fixture.RegistrationCategoryId]);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new ProductEntity
        {
            SupplierId = supplier.SupplierId,
            CategoryId = fixture.RegistrationCategoryId,
            Name = $"Persistence verification upload product {Guid.NewGuid():N}",
            Description = "Synthetic Product Image persistence verification fixture.",
            Price = 10m,
            StockQuantity = 2,
            WarrantyDurationMonths = 1,
            CreatedAt = DateTime.UtcNow
        };
        db.Set<ProductEntity>().Add(product);
        await db.SaveChangesAsync();
        return (supplier.UserId, product.Id);
    }

    private static async Task<ProductImagePersistenceIdentity> InsertUncommittedImageAsync(
        ApplicationDbContext db,
        int productId,
        string storageKey)
    {
        var product = await db.Set<ProductEntity>().SingleAsync(candidate => candidate.Id == productId);
        var image = new ProductImage(storageKey);
        Assert.True(product.TryAddImage(image));
        db.Set<ProductImage>().Add(image);
        await db.SaveChangesAsync();
        return new ProductImagePersistenceIdentity(image.Id, image.ProductId, image.StorageKey);
    }

    private static async Task<string> CreatePromotedFileAsync(IProductImageStorage storage)
    {
        var key = storage.GenerateStorageKey();
        var bytes = new byte[] { 0x41, 0x50, 0x49, 0x30, 0x35 };
        await using var source = new MemoryStream(bytes, writable: false);
        await storage.StageAsync(key, source, bytes.Length, CancellationToken.None);
        await storage.PromoteAsync(key, CancellationToken.None);
        Array.Clear(bytes);
        return key;
    }

    private async Task AssertVerificationWaitsOnDatabaseLockAsync(int sessionId)
    {
        var builder = new SqlConnectionStringBuilder(fixture.GetTestConnectionString())
        {
            InitialCatalog = "master"
        };
        await using var connection = new SqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT [wait_type] FROM sys.dm_exec_requests WHERE [session_id] = @SessionId;";
        command.CommandTimeout = 2;
        command.Parameters.Add(new SqlParameter("@SessionId", SqlDbType.Int) { Value = sessionId });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(10))
        {
            var waitType = Convert.ToString(await command.ExecuteScalarAsync(timeout.Token));
            if (waitType?.StartsWith("LCK_M_", StringComparison.OrdinalIgnoreCase) == true)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), timeout.Token);
        }

        throw new TimeoutException("The independent Product Image verification query did not enter a SQL Server lock wait.");
    }

    private async Task WaitForStagingCleanupAsync()
    {
        var staging = Path.Combine(fixture.ProductImageStorageRoot, "Staging");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (Directory.GetFiles(staging).Length != 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), timeout.Token);
        }
    }

    private async Task WithReadCommittedSnapshotAsync(Func<Task> scenario)
    {
        await fixture.EnableReadCommittedSnapshotAsync();
        try
        {
            await scenario();
        }
        finally
        {
            await fixture.DisableReadCommittedSnapshotAsync();
        }
    }

    private static HttpRequestMessage CreateUploadRequest(int productId, string token, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
        {
            Name = "\"file\"",
            FileName = "\"synthetic.png\""
        };
        form.Add(content);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/supplier/products/{productId}/images")
        {
            Content = form
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

}
