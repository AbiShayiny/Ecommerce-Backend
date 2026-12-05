using System.Data;
using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

public sealed class ProductImageDeletionService(
    ApplicationDbContext dbContext,
    IProductRepository products,
    IAuthSessionService sessions,
    IJwtAccountStateReader jwtAccountState,
    ISupplierIdentityService supplierIdentity,
    ISupplierEligibilityService supplierEligibility,
    IProductImageStorage storage,
    IProductImageDeletionVerifier persistenceVerifier,
    ILogger<ProductImageDeletionService> logger) : IProductImageDeletionService
{
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);

    public async Task<ProductImageDeletionResult> DeleteAsync(
        int productId,
        int imageId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var initialEligibility = await CheckCurrentSupplierAsync(
            principal, account, sessionId, cancellationToken);
        if (initialEligibility.Status != ProductImageDeletionStatus.Deleted)
        {
            return new(initialEligibility.Status);
        }

        var preflight = await products.GetOwnedProductImageUploadPreflightAsync(
            productId, initialEligibility.SupplierId, cancellationToken);
        if (preflight is null)
        {
            return new(ProductImageDeletionStatus.NotFound);
        }

        var deletionId = Guid.NewGuid();
        var commitAttempted = false;
        var deletionConfirmed = false;
        var deleteFile = false;
        ProductImagePersistenceIdentity? identity = null;
        var transactionResult = ProductImageDeletionStatus.Conflict;

        try
        {
            // Keep the same account -> roles -> Supplier -> session -> Product order as image upload.
            await using (var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken))
            {
                var lockedEligibility = await LockAndResolveSupplierAsync(account, sessionId, cancellationToken);
                if (lockedEligibility.Status != ProductImageDeletionStatus.Deleted)
                {
                    transactionResult = lockedEligibility.Status;
                }
                else
                {
                    var product = await products.LockOwnedProductForImageUploadAsync(
                        productId, lockedEligibility.SupplierId, cancellationToken);
                    if (product is null)
                    {
                        transactionResult = ProductImageDeletionStatus.NotFound;
                    }
                    else
                    {
                        var image = product.Images.SingleOrDefault(candidate => candidate.Id == imageId);
                        if (image is null)
                        {
                            transactionResult = ProductImageDeletionStatus.NotFound;
                        }
                        else if (product.ModerationStatus == ProductModerationStatus.Suspended ||
                                 product.Status is not (ProductStatus.Draft or ProductStatus.Published or ProductStatus.Deactivated))
                        {
                            transactionResult = ProductImageDeletionStatus.Conflict;
                        }
                        else if (!product.CanRemoveImage(imageId))
                        {
                            transactionResult = ProductImageDeletionStatus.Conflict;
                        }
                        else
                        {
                            identity = new ProductImagePersistenceIdentity(
                                image.Id, image.ProductId, image.StorageKey);

                            // StorageKey is generated server-side and never supplied by clients.
                            // Still check existing references under a locking read so malformed or
                            // legacy shared references never cause deletion of another image's file.
                            var otherReferenceId = await dbContext.Database.SqlQuery<int>($"""
                                SELECT TOP (1) [Id] AS [Value]
                                FROM [dbo].[ProductImage] WITH (UPDLOCK, HOLDLOCK)
                                WHERE [StorageKey] = {image.StorageKey} AND [Id] <> {image.Id}
                                """).FirstOrDefaultAsync(cancellationToken);
                            deleteFile = otherReferenceId == 0;

                            if (!product.TryRemoveImage(imageId, out var removedImage) || removedImage is null)
                            {
                                transactionResult = ProductImageDeletionStatus.Conflict;
                            }
                            else
                            {
                                dbContext.Set<ProductImage>().Remove(removedImage);
                                await dbContext.SaveChangesAsync(cancellationToken);
                                commitAttempted = true;
                                await transaction.CommitAsync(cancellationToken);
                                deletionConfirmed = true;
                                transactionResult = ProductImageDeletionStatus.Deleted;
                            }
                        }
                    }
                }
            }

            if (!deletionConfirmed)
            {
                return new(transactionResult);
            }

            await CleanupFinalSafelyAsync(identity!.Value, deletionId, deleteFile);
            cancellationToken.ThrowIfCancellationRequested();
            return new(ProductImageDeletionStatus.Deleted);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (commitAttempted && identity is { } expected)
            {
                var outcome = await persistenceVerifier.VerifyAsync(
                    dbContext.Database.GetDbConnection(), expected, deletionId);
                if (outcome == ProductImageDeletionVerificationOutcome.Deleted)
                {
                    deletionConfirmed = true;
                    await CleanupFinalSafelyAsync(expected, deletionId, deleteFile);
                }
            }

            throw;
        }
        catch (Exception failure) when (commitAttempted && identity is not null)
        {
            var expected = identity.Value;
            var outcome = await persistenceVerifier.VerifyAsync(
                dbContext.Database.GetDbConnection(), expected, deletionId);
            if (outcome == ProductImageDeletionVerificationOutcome.Deleted)
            {
                await CleanupFinalSafelyAsync(expected, deletionId, deleteFile);
                logger.LogWarning(
                    "Product Image deletion {DeletionId} had an ambiguous commit response; deletion was confirmed.",
                    deletionId);
                cancellationToken.ThrowIfCancellationRequested();
                return new(ProductImageDeletionStatus.Deleted);
            }

            if (outcome == ProductImageDeletionVerificationOutcome.Unknown)
            {
                logger.LogCritical(
                    "Product Image deletion {DeletionId} has an unresolved database outcome. Storage was preserved for reconciliation.",
                    deletionId);
                throw new ProductImageDeletionOutcomeUnknownException();
            }

            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            throw;
        }
    }

    private async Task<LockedSupplierResult> CheckCurrentSupplierAsync(
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        if (principal.Identity?.IsAuthenticated != true || account.UserId == Guid.Empty || sessionId == Guid.Empty)
        {
            return new(ProductImageDeletionStatus.Unauthorized, 0);
        }

        var state = await jwtAccountState.CheckAsync(account.UserId, account.TokenVersion, cancellationToken);
        if (state == JwtAccountState.DatabaseUnavailable)
        {
            return new(ProductImageDeletionStatus.DatabaseUnavailable, 0);
        }

        if (state != JwtAccountState.Current ||
            !await sessions.ValidateSessionAsync(sessionId, account.UserId, UserRoles.Supplier, cancellationToken))
        {
            return new(ProductImageDeletionStatus.Unauthorized, 0);
        }

        var identity = await supplierIdentity.ResolveAsync(principal, cancellationToken);
        if (identity.ApplicationUserId != account.UserId)
        {
            return new(ProductImageDeletionStatus.Forbidden, 0);
        }

        var eligibility = supplierEligibility.Evaluate(identity, SupplierEligibilityOperation.CreateProduct);
        return eligibility.IsAllowed && eligibility.SupplierId is > 0
            ? new(ProductImageDeletionStatus.Deleted, eligibility.SupplierId.Value)
            : new(ProductImageDeletionStatus.Forbidden, 0);
    }

    private async Task<LockedSupplierResult> LockAndResolveSupplierAsync(
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var nowOffset = DateTimeOffset.UtcNow;
        var user = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (HOLDLOCK) WHERE [Id] = {account.UserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != account.TokenVersion ||
            (user.LockoutEnabled && user.LockoutEnd is { } lockoutEnd && lockoutEnd >= nowOffset))
        {
            return new(ProductImageDeletionStatus.Unauthorized, 0);
        }

        var roles = await dbContext.Database.SqlQuery<string>($"""
            SELECT [r].[Name] AS [Value]
            FROM [dbo].[AspNetUserRoles] AS [ur] WITH (HOLDLOCK)
            INNER JOIN [dbo].[AspNetRoles] AS [r] WITH (HOLDLOCK) ON [r].[Id] = [ur].[RoleId]
            WHERE [ur].[UserId] = {account.UserId}
            """).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
        {
            return new(ProductImageDeletionStatus.Forbidden, 0);
        }

        var suppliers = await dbContext.Suppliers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Suppliers] WITH (HOLDLOCK)
            WHERE [ApplicationUserId] = {account.UserId}
            """).AsNoTracking().Take(2).ToListAsync(cancellationToken);
        if (suppliers.Count != 1 || suppliers[0].ApprovalStatus != SupplierApprovalStatus.Approved)
        {
            return new(ProductImageDeletionStatus.Forbidden, 0);
        }

        var session = await dbContext.AuthSessions.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AuthSessions] WITH (HOLDLOCK)
            WHERE [Id] = {sessionId} AND [UserId] = {account.UserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (session is null || session.Role != UserRoles.Supplier || session.RevokedAtUtc is not null ||
            session.IdleExpiresAtUtc <= now || session.AbsoluteExpiresAtUtc <= now)
        {
            return new(ProductImageDeletionStatus.Unauthorized, 0);
        }

        return new(ProductImageDeletionStatus.Deleted, suppliers[0].Id);
    }

    private async Task CleanupFinalSafelyAsync(
        ProductImagePersistenceIdentity identity,
        Guid deletionId,
        bool deleteFile)
    {
        if (!deleteFile)
        {
            logger.LogWarning(
                "Product Image deletion {DeletionId} found another database reference for the storage key. The physical file was preserved for reconciliation.",
                deletionId);
            return;
        }

        using var cleanup = new CancellationTokenSource(CleanupTimeout);
        try
        {
            await storage.DeleteFinalAsync(identity.StorageKey, cleanup.Token);
        }
        catch (Exception failure)
        {
            // The database deletion is already committed. Preserve the orphan for the documented
            // reconciliation process and return logical success to the caller.
            logger.LogCritical(
                "Product Image deletion {DeletionId} committed, but physical cleanup failed. Reconcile the private storage entry. Failure type {FailureType}.",
                deletionId,
                failure.GetType().Name);
        }
    }

    private sealed record LockedSupplierResult(ProductImageDeletionStatus Status, int SupplierId);
}

public sealed class ProductImageDeletionOutcomeUnknownException : Exception
{
    public ProductImageDeletionOutcomeUnknownException()
        : base("Product Image deletion outcome could not be established.")
    {
    }
}
