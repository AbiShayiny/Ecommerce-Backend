using System.Data;
using System.Runtime.ExceptionServices;
using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Product;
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
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

public sealed class ProductImageReorderingService(
    ApplicationDbContext dbContext,
    IProductRepository products,
    IAuthSessionService sessions,
    IJwtAccountStateReader jwtAccountState,
    ISupplierIdentityService supplierIdentity,
    ISupplierEligibilityService supplierEligibility,
    IValidator<ReorderProductImagesRequest> requestValidator,
    IProductImageReorderVerifier persistenceVerifier,
    ILogger<ProductImageReorderingService> logger) : IProductImageReorderingService
{
    public async Task<ProductImageReorderingResult> ReorderAsync(
        int productId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        ReorderProductImagesRequest request,
        CancellationToken cancellationToken)
    {
        var validation = await requestValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid || request.ImageIds is null)
        {
            return new(ProductImageReorderingStatus.InvalidRequest);
        }

        var initialEligibility = await CheckCurrentSupplierAsync(
            principal, account, sessionId, cancellationToken);
        if (initialEligibility.Status != ProductImageReorderingStatus.Reordered)
        {
            return new(initialEligibility.Status);
        }

        var preflight = await products.GetOwnedProductImageUploadPreflightAsync(
            productId, initialEligibility.SupplierId, cancellationToken);
        if (preflight is null)
        {
            return new(ProductImageReorderingStatus.NotFound);
        }

        if (preflight.ModerationStatus == ProductModerationStatus.Suspended ||
            preflight.Status is not (ProductStatus.Draft or ProductStatus.Published or ProductStatus.Deactivated))
        {
            return new(ProductImageReorderingStatus.Conflict);
        }

        var reorderId = Guid.NewGuid();
        var commitAttempted = false;
        int[]? previousOrder = null;
        int[]? desiredOrder = null;
        ProductEntity? reorderedProduct = null;

        try
        {
            await using (var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken))
            {
                // Maintain the Product Image mutation lock order: account -> role -> Supplier ->
                // session -> Product. Upload and deletion use this same order and Product row lock.
                var lockedEligibility = await LockAndResolveSupplierAsync(account, sessionId, cancellationToken);
                if (lockedEligibility.Status != ProductImageReorderingStatus.Reordered)
                {
                    return new(lockedEligibility.Status);
                }

                var product = await products.LockOwnedProductForImageReorderingAsync(
                    productId, lockedEligibility.SupplierId, cancellationToken);
                if (product is null)
                {
                    return new(ProductImageReorderingStatus.NotFound);
                }

                if (product.ModerationStatus == ProductModerationStatus.Suspended ||
                    product.Status is not (ProductStatus.Draft or ProductStatus.Published or ProductStatus.Deactivated))
                {
                    return new(ProductImageReorderingStatus.Conflict);
                }

                var requestedIds = request.ImageIds;
                var currentImages = product.Images.OrderBy(image => image.DisplayOrder)
                    .ThenBy(image => image.Id).ToArray();
                if (requestedIds.Count == 0 && currentImages.Length != 0)
                {
                    return new(ProductImageReorderingStatus.InvalidRequest);
                }

                if (requestedIds.Count != currentImages.Length ||
                    !requestedIds.Order().SequenceEqual(currentImages.Select(image => image.Id).Order()))
                {
                    return new(ProductImageReorderingStatus.Conflict);
                }

                if (product.Status == ProductStatus.Published &&
                    !currentImages.Any(image => image.ModerationStatus == ProductImageModerationStatus.Approved))
                {
                    return new(ProductImageReorderingStatus.Conflict);
                }

                previousOrder = currentImages.Select(image => image.Id).ToArray();
                desiredOrder = requestedIds.ToArray();
                reorderedProduct = product;

                var orderAlreadyStored = currentImages.Length == desiredOrder.Length &&
                    currentImages.Select((image, index) => image.DisplayOrder == index && image.Id == desiredOrder[index])
                        .All(matches => matches);
                if (!orderAlreadyStored && !product.TryReorderImages(requestedIds))
                {
                    return new(ProductImageReorderingStatus.Conflict);
                }

                if (!orderAlreadyStored)
                {
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                commitAttempted = true;
                await transaction.CommitAsync(cancellationToken);
            }

            return new(ProductImageReorderingStatus.Reordered,
                ProductImageMapper.MapSupplierImages(reorderedProduct!));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (commitAttempted && previousOrder is not null && desiredOrder is not null)
            {
                var outcome = await persistenceVerifier.VerifyAsync(
                    dbContext.Database.GetDbConnection(), productId, desiredOrder, previousOrder, reorderId);
                if (outcome == ProductImageReorderVerificationOutcome.Unknown)
                {
                    logger.LogCritical(
                        "Product Image reorder {ReorderId} outcome remains unresolved after request cancellation.",
                        reorderId);
                }
            }

            throw;
        }
        catch (Exception failure) when (commitAttempted && previousOrder is not null && desiredOrder is not null)
        {
            var outcome = await persistenceVerifier.VerifyAsync(
                dbContext.Database.GetDbConnection(), productId, desiredOrder, previousOrder, reorderId);
            if (outcome == ProductImageReorderVerificationOutcome.DesiredOrder)
            {
                logger.LogWarning(
                    "Product Image reorder {ReorderId} had an ambiguous commit response; the requested order was confirmed.",
                    reorderId);
                cancellationToken.ThrowIfCancellationRequested();
                return new(ProductImageReorderingStatus.Reordered,
                    ProductImageMapper.MapSupplierImages(reorderedProduct!));
            }

            if (outcome == ProductImageReorderVerificationOutcome.Unknown)
            {
                logger.LogCritical(
                    "Product Image reorder {ReorderId} has an unresolved database outcome.", reorderId);
                throw new ProductImageReorderOutcomeUnknownException();
            }

            ExceptionDispatchInfo.Capture(failure).Throw();
            throw;
        }
    }

    private async Task<EligibilityResult> CheckCurrentSupplierAsync(
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        if (principal.Identity?.IsAuthenticated != true || account.UserId == Guid.Empty || sessionId == Guid.Empty)
        {
            return new(ProductImageReorderingStatus.Unauthorized, 0);
        }

        var state = await jwtAccountState.CheckAsync(account.UserId, account.TokenVersion, cancellationToken);
        if (state == JwtAccountState.DatabaseUnavailable)
        {
            return new(ProductImageReorderingStatus.DatabaseUnavailable, 0);
        }

        if (state != JwtAccountState.Current ||
            !await sessions.ValidateSessionAsync(sessionId, account.UserId, UserRoles.Supplier, cancellationToken))
        {
            return new(ProductImageReorderingStatus.Unauthorized, 0);
        }

        var identity = await supplierIdentity.ResolveAsync(principal, cancellationToken);
        if (identity.ApplicationUserId != account.UserId)
        {
            return new(ProductImageReorderingStatus.Forbidden, 0);
        }

        var eligibility = supplierEligibility.Evaluate(identity, SupplierEligibilityOperation.CreateProduct);
        return eligibility.IsAllowed && eligibility.SupplierId is > 0
            ? new(ProductImageReorderingStatus.Reordered, eligibility.SupplierId.Value)
            : new(ProductImageReorderingStatus.Forbidden, 0);
    }

    private async Task<EligibilityResult> LockAndResolveSupplierAsync(
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var nowOffset = DateTimeOffset.UtcNow;
        var user = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (HOLDLOCK) WHERE [Id] = {account.UserId}
            """).TagWith("ProductImageReorderAccountLock")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != account.TokenVersion ||
            (user.LockoutEnabled && user.LockoutEnd is { } lockoutEnd && lockoutEnd >= nowOffset))
        {
            return new(ProductImageReorderingStatus.Unauthorized, 0);
        }

        var roles = await dbContext.Database.SqlQuery<string>($"""
            SELECT [r].[Name] AS [Value]
            FROM [dbo].[AspNetUserRoles] AS [ur] WITH (HOLDLOCK)
            INNER JOIN [dbo].[AspNetRoles] AS [r] WITH (HOLDLOCK) ON [r].[Id] = [ur].[RoleId]
            WHERE [ur].[UserId] = {account.UserId}
            """).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
        {
            return new(ProductImageReorderingStatus.Forbidden, 0);
        }

        var suppliers = await dbContext.Suppliers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Suppliers] WITH (HOLDLOCK)
            WHERE [ApplicationUserId] = {account.UserId}
            """).TagWith("ProductImageReorderSupplierLock")
            .AsNoTracking().Take(2).ToListAsync(cancellationToken);
        if (suppliers.Count != 1 || suppliers[0].ApprovalStatus != SupplierApprovalStatus.Approved)
        {
            return new(ProductImageReorderingStatus.Forbidden, 0);
        }

        var session = await dbContext.AuthSessions.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AuthSessions] WITH (HOLDLOCK)
            WHERE [Id] = {sessionId} AND [UserId] = {account.UserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (session is null || session.Role != UserRoles.Supplier || session.RevokedAtUtc is not null ||
            session.IdleExpiresAtUtc <= now || session.AbsoluteExpiresAtUtc <= now)
        {
            return new(ProductImageReorderingStatus.Unauthorized, 0);
        }

        return new(ProductImageReorderingStatus.Reordered, suppliers[0].Id);
    }

    private sealed record EligibilityResult(ProductImageReorderingStatus Status, int SupplierId);
}

public sealed class ProductImageReorderOutcomeUnknownException : Exception
{
    public ProductImageReorderOutcomeUnknownException()
        : base("Product Image reorder outcome could not be established.")
    {
    }
}
