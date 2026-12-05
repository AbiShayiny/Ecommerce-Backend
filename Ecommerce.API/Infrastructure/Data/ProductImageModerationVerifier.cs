using System.Data;
using System.Data.Common;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Entities.Product;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class ProductImageModerationVerifier(
    IServiceScopeFactory scopeFactory,
    ILogger<ProductImageModerationVerifier> logger) : IProductImageModerationVerifier
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(5);

    public async Task<ProductImageModerationVerificationOutcome> VerifyAsync(
        DbConnection originalConnection,
        ProductImageModerationExpectedState expected,
        Guid operationId)
    {
        ArgumentNullException.ThrowIfNull(originalConnection);
        if (expected.ProductId <= 0 || expected.ImageId <= 0 || string.IsNullOrWhiteSpace(expected.StorageKey))
        {
            return ProductImageModerationVerificationOutcome.Unknown;
        }

        using var timeout = new CancellationTokenSource(VerificationTimeout);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var verificationDb = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (ReferenceEquals(originalConnection, verificationDb.Database.GetDbConnection()))
            {
                logger.LogCritical(
                    "Admin Product Image moderation {OperationId} verification did not receive an independent connection.",
                    operationId);
                return ProductImageModerationVerificationOutcome.Unknown;
            }

            await verificationDb.Database.OpenConnectionAsync(timeout.Token);
            await using var transaction = await verificationDb.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, timeout.Token);
            verificationDb.Database.SetCommandTimeout((int)VerificationTimeout.TotalSeconds);
            var product = await verificationDb.Set<ProductEntity>()
                .FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[Product] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [Id] = {expected.ProductId}
                    """)
                .TagWith("ProductImageModerationVerification")
                .AsNoTracking()
                .SingleOrDefaultAsync(timeout.Token);
            if (product is null)
            {
                return ProductImageModerationVerificationOutcome.Unknown;
            }

            var persisted = await verificationDb.Set<ProductImage>()
                .FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[ProductImage] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [Id] = {expected.ImageId} AND [ProductId] = {expected.ProductId}
                    """)
                .TagWith("ProductImageModerationVerification")
                .AsNoTracking()
                .SingleOrDefaultAsync(timeout.Token);
            return persisted is not null &&
                   string.Equals(persisted.StorageKey, expected.StorageKey, StringComparison.Ordinal) &&
                   persisted.ModerationStatus == expected.ModerationStatus &&
                   string.Equals(persisted.RejectionReason, expected.RejectionReason, StringComparison.Ordinal) &&
                   persisted.DisplayOrder == expected.DisplayOrder && persisted.IsPrimary == expected.IsPrimary
                ? ProductImageModerationVerificationOutcome.ExpectedState
                : ProductImageModerationVerificationOutcome.Unknown;
        }
        catch (Exception failure)
        {
            logger.LogCritical(
                "Admin Product Image moderation {OperationId} persistence verification was inconclusive. Failure type {FailureType}.",
                operationId,
                failure.GetType().Name);
            return ProductImageModerationVerificationOutcome.Unknown;
        }
    }
}
