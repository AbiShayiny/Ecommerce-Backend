using System.Data;
using System.Data.Common;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Entities.Product;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class ProductImageDeletionVerifier(
    IServiceScopeFactory scopeFactory,
    ILogger<ProductImageDeletionVerifier> logger) : IProductImageDeletionVerifier
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(5);

    public async Task<ProductImageDeletionVerificationOutcome> VerifyAsync(
        DbConnection originalConnection,
        ProductImagePersistenceIdentity expected,
        Guid deletionId)
    {
        ArgumentNullException.ThrowIfNull(originalConnection);
        if (expected.Id <= 0 || expected.ProductId <= 0 || string.IsNullOrWhiteSpace(expected.StorageKey))
        {
            return ProductImageDeletionVerificationOutcome.Unknown;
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
                    "Product Image deletion {DeletionId} verification did not receive an independent connection.",
                    deletionId);
                return ProductImageDeletionVerificationOutcome.Unknown;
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
                .TagWith("ProductImageDeletionVerification")
                .AsNoTracking()
                .SingleOrDefaultAsync(timeout.Token);
            if (persisted is null)
            {
                // UPDLOCK/HOLDLOCK in SERIALIZABLE bypasses RCSI's snapshot read. The read waits
                // for an unresolved delete of this key before absence is treated as confirmation.
                return ProductImageDeletionVerificationOutcome.Deleted;
            }

            return persisted.Id == expected.Id &&
                   persisted.ProductId == expected.ProductId &&
                   string.Equals(persisted.StorageKey, expected.StorageKey, StringComparison.Ordinal)
                ? ProductImageDeletionVerificationOutcome.NotDeleted
                : ProductImageDeletionVerificationOutcome.Unknown;
        }
        catch (Exception failure)
        {
            logger.LogCritical(
                "Product Image deletion {DeletionId} persistence verification was inconclusive. Failure type {FailureType}.",
                deletionId,
                failure.GetType().Name);
            return ProductImageDeletionVerificationOutcome.Unknown;
        }
    }
}
