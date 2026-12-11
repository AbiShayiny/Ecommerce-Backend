using System.Data;
using System.Data.Common;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Entities.Product;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class ProductImagePersistenceVerifier(
    IServiceScopeFactory scopeFactory,
    ILogger<ProductImagePersistenceVerifier> logger) : IProductImagePersistenceVerifier
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(5);

    public async Task<ProductImagePersistenceVerificationOutcome> VerifyAsync(
        DbConnection originalConnection,
        ProductImagePersistenceIdentity expected,
        Guid uploadId)
    {
        ArgumentNullException.ThrowIfNull(originalConnection);
        if (expected.Id <= 0 || expected.ProductId <= 0 || string.IsNullOrWhiteSpace(expected.StorageKey))
        {
            return ProductImagePersistenceVerificationOutcome.Unknown;
        }

        using var timeout = new CancellationTokenSource(VerificationTimeout);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var verificationDb = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var verificationConnection = verificationDb.Database.GetDbConnection();
            if (ReferenceEquals(originalConnection, verificationConnection))
            {
                logger.LogCritical(
                    "Product Image upload {UploadId} verification did not receive an independent connection.",
                    uploadId);
                return ProductImagePersistenceVerificationOutcome.Unknown;
            }

            await verificationDb.Database.OpenConnectionAsync(timeout.Token);
            await using var verificationTransaction = await verificationDb.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, timeout.Token);
            verificationDb.Database.SetCommandTimeout((int)VerificationTimeout.TotalSeconds);
            var persisted = await verificationDb.Set<ProductImage>()
                .FromSqlInterpolated($"""
                    SELECT *
                    FROM [dbo].[ProductImage] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [Id] = {expected.Id}
                    """)
                .TagWith("ProductImagePersistenceVerification")
                .AsNoTracking()
                .SingleOrDefaultAsync(timeout.Token);
            if (persisted is null)
            {
                // SERIALIZABLE uses locking reads even when READ_COMMITTED_SNAPSHOT is enabled.
                // Since the original transaction already owns this identity's insert lock, absence
                // is definitive only after that transaction has committed or rolled back.
                return ProductImagePersistenceVerificationOutcome.NotCommitted;
            }

            return persisted.Id == expected.Id &&
                   persisted.ProductId == expected.ProductId &&
                   string.Equals(persisted.StorageKey, expected.StorageKey, StringComparison.Ordinal)
                ? ProductImagePersistenceVerificationOutcome.Committed
                : ProductImagePersistenceVerificationOutcome.Unknown;
        }
        catch (Exception failure)
        {
            logger.LogCritical(
                "Product Image upload {UploadId} persistence verification was inconclusive. Failure type {FailureType}.",
                uploadId,
                failure.GetType().Name);
            return ProductImagePersistenceVerificationOutcome.Unknown;
        }
    }

}
