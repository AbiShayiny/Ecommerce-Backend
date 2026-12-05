using System.Data;
using System.Data.Common;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Entities.Product;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class ProductImageReorderVerifier(
    IServiceScopeFactory scopeFactory,
    ILogger<ProductImageReorderVerifier> logger) : IProductImageReorderVerifier
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(5);

    public async Task<ProductImageReorderVerificationOutcome> VerifyAsync(
        DbConnection originalConnection,
        int productId,
        IReadOnlyList<int> desiredOrder,
        IReadOnlyList<int> previousOrder,
        Guid reorderId)
    {
        ArgumentNullException.ThrowIfNull(originalConnection);
        if (productId <= 0 || desiredOrder is null || previousOrder is null || reorderId == Guid.Empty)
        {
            return ProductImageReorderVerificationOutcome.Unknown;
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
                    "Product Image reorder {ReorderId} verification did not receive an independent connection.", reorderId);
                return ProductImageReorderVerificationOutcome.Unknown;
            }

            await verificationDb.Database.OpenConnectionAsync(timeout.Token);
            await using var transaction = await verificationDb.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, timeout.Token);
            verificationDb.Database.SetCommandTimeout((int)VerificationTimeout.TotalSeconds);

            var product = await verificationDb.Set<ProductEntity>()
                .FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[Product] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [Id] = {productId}
                    """)
                .TagWith("ProductImageReorderVerification")
                .AsNoTracking()
                .SingleOrDefaultAsync(timeout.Token);
            if (product is null)
            {
                return ProductImageReorderVerificationOutcome.Unknown;
            }

            var images = await verificationDb.Set<ProductImage>()
                .FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[ProductImage] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [ProductId] = {productId}
                    """)
                .AsNoTracking()
                .ToListAsync(timeout.Token);
            var current = images.OrderBy(image => image.DisplayOrder).ThenBy(image => image.Id).ToArray();
            if (Matches(current, desiredOrder))
            {
                return ProductImageReorderVerificationOutcome.DesiredOrder;
            }

            return Matches(current, previousOrder)
                ? ProductImageReorderVerificationOutcome.PreviousOrder
                : ProductImageReorderVerificationOutcome.Unknown;
        }
        catch (Exception failure)
        {
            logger.LogCritical(
                "Product Image reorder {ReorderId} persistence verification was inconclusive. Failure type {FailureType}.",
                reorderId,
                failure.GetType().Name);
            return ProductImageReorderVerificationOutcome.Unknown;
        }
    }

    private static bool Matches(IReadOnlyList<ProductImage> images, IReadOnlyList<int> order) =>
        images.Count == order.Count &&
        images.Select((image, index) => image.Id == order[index] && image.DisplayOrder == index).All(match => match);
}
