using System.Data;
using System.Data.Common;
using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using FluentValidation;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminProductImageModerationService(
    ApplicationDbContext dbContext,
    IProductRepository products,
    IAuthSessionService sessions,
    IJwtAccountStateReader jwtAccountState,
    IProductImageContentReader contentReader,
    IProductImageModerationVerifier persistenceVerifier,
    IValidator<AdminProductImageModerationRequest> requestValidator,
    ILogger<AdminProductImageModerationService> logger) : IAdminProductImageModerationService
{
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(5);

    public async Task<AdminProductImageModerationResult> ModerateAsync(
        int productId,
        int imageId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount admin,
        Guid sessionId,
        AdminProductImageModerationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var validation = await requestValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid || productId <= 0 || imageId <= 0)
        {
            return new(AdminProductImageModerationStatus.InvalidRequest);
        }

        if (principal.Identity?.IsAuthenticated != true || admin.UserId == Guid.Empty ||
            admin.TokenVersion < 0 || sessionId == Guid.Empty)
        {
            return new(AdminProductImageModerationStatus.Unauthorized);
        }

        bool currentAdminSession;
        try
        {
            var initialState = await jwtAccountState.CheckAsync(admin.UserId, admin.TokenVersion, cancellationToken);
            if (initialState == JwtAccountState.DatabaseUnavailable)
            {
                return new(AdminProductImageModerationStatus.DatabaseUnavailable);
            }

            if (initialState != JwtAccountState.Current)
            {
                return new(AdminProductImageModerationStatus.Unauthorized);
            }

            currentAdminSession = await sessions.ValidateSessionAsync(
                sessionId, admin.UserId, UserRoles.Admin, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure) when (IsDatabaseUnavailable(failure))
        {
            logger.LogWarning(failure, "Admin Product Image moderation authorization data is unavailable.");
            return new(AdminProductImageModerationStatus.DatabaseUnavailable);
        }

        if (!currentAdminSession)
        {
            return new(AdminProductImageModerationStatus.Unauthorized);
        }

        var targetStatus = string.Equals(request.ModerationStatus, "Approved", StringComparison.OrdinalIgnoreCase)
            ? ProductImageModerationStatus.Approved
            : ProductImageModerationStatus.Rejected;
        var normalizedReason = targetStatus == ProductImageModerationStatus.Rejected
            ? request.RejectionReason!.Trim()
            : null;
        var operationId = Guid.NewGuid();
        var commitAttempted = false;
        ProductImageModerationExpectedState? expectedState = null;
        AdminProductImageModerationResponse? successResponse = null;

        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            var authorization = await LockAndValidateAdminAsync(admin, sessionId, cancellationToken);
            if (authorization != AdminProductImageModerationStatus.Moderated)
            {
                return new(authorization);
            }

            var product = await products.LockProductForImageModerationAsync(productId, cancellationToken);
            if (product is null)
            {
                return new(AdminProductImageModerationStatus.NotFound);
            }

            if (product.Status is not (ProductStatus.Draft or ProductStatus.Published or ProductStatus.Deactivated) ||
                product.ModerationStatus is not (ProductModerationStatus.Active or ProductModerationStatus.Suspended))
            {
                return new(AdminProductImageModerationStatus.Conflict);
            }

            var image = product.Images.SingleOrDefault(candidate => candidate.Id == imageId);
            if (image is null || image.ProductId != productId)
            {
                return new(AdminProductImageModerationStatus.NotFound);
            }

            if (image.ModerationStatus is not
                (ProductImageModerationStatus.Pending or ProductImageModerationStatus.Approved or
                 ProductImageModerationStatus.Rejected))
            {
                return new(AdminProductImageModerationStatus.Conflict);
            }

            var sameApprovedState = targetStatus == ProductImageModerationStatus.Approved &&
                image.ModerationStatus == ProductImageModerationStatus.Approved && image.RejectionReason is null;
            var sameRejectedState = targetStatus == ProductImageModerationStatus.Rejected &&
                image.ModerationStatus == ProductImageModerationStatus.Rejected &&
                string.Equals(image.RejectionReason?.Trim(), normalizedReason, StringComparison.Ordinal) && !image.IsPrimary;
            var noOp = sameApprovedState || sameRejectedState;

            if (noOp)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return new(AdminProductImageModerationStatus.Moderated, Map(product, image));
            }

            if (targetStatus == ProductImageModerationStatus.Approved)
            {
                var contentStatus = await ValidateStoredContentAsync(image.StorageKey, cancellationToken);
                if (contentStatus != AdminProductImageModerationStatus.Moderated)
                {
                    return new(contentStatus);
                }
            }

            var changed = targetStatus == ProductImageModerationStatus.Approved
                ? product.TryApproveImage(imageId)
                : product.TryRejectImage(imageId, normalizedReason);
            if (!changed)
            {
                return new(AdminProductImageModerationStatus.Conflict);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            expectedState = new ProductImageModerationExpectedState(
                product.Id,
                image.Id,
                image.StorageKey,
                image.ModerationStatus,
                image.RejectionReason,
                image.DisplayOrder,
                image.IsPrimary);

            successResponse = Map(product, image);
            commitAttempted = true;
            await transaction.CommitAsync(cancellationToken);
            return new(AdminProductImageModerationStatus.Moderated, successResponse);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (commitAttempted && expectedState is not null)
            {
                _ = await persistenceVerifier.VerifyAsync(
                    dbContext.Database.GetDbConnection(), expectedState, operationId);
            }

            throw;
        }
        catch (Exception failure) when (commitAttempted && expectedState is not null)
        {
            var verification = await persistenceVerifier.VerifyAsync(
                dbContext.Database.GetDbConnection(), expectedState, operationId);
            if (verification == ProductImageModerationVerificationOutcome.ExpectedState)
            {
                logger.LogWarning(
                    "Admin Product Image moderation {OperationId} had an ambiguous commit response; the requested image state was confirmed.",
                    operationId);
                cancellationToken.ThrowIfCancellationRequested();
                return new(AdminProductImageModerationStatus.Moderated, successResponse);
            }

            logger.LogCritical(
                "Admin Product Image moderation {OperationId} has an unresolved database outcome. Failure type {FailureType}.",
                operationId,
                failure.GetType().Name);
            return new(AdminProductImageModerationStatus.OutcomeUnknown);
        }
        catch (Exception failure) when (IsDatabaseUnavailable(failure))
        {
            logger.LogWarning(failure, "Admin Product Image moderation database access is unavailable.");
            return new(AdminProductImageModerationStatus.DatabaseUnavailable);
        }
    }

    private async Task<AdminProductImageModerationStatus> LockAndValidateAdminAsync(
        AuthenticatedJwtAccount admin,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var user = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {admin.UserId}
            """)
            .TagWith("AdminProductImageModerationAccountLock")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        if (user is null || !user.IsActive || user.TokenVersion != admin.TokenVersion ||
            user.LockoutEnabled && user.LockoutEnd is { } lockoutEnd && lockoutEnd >= now)
        {
            return AdminProductImageModerationStatus.Unauthorized;
        }

        var roleNames = await dbContext.Database.SqlQuery<string>($"""
            SELECT [r].[Name] AS [Value]
            FROM [dbo].[AspNetUserRoles] AS [ur] WITH (UPDLOCK, HOLDLOCK)
            INNER JOIN [dbo].[AspNetRoles] AS [r] WITH (UPDLOCK, HOLDLOCK) ON [r].[Id] = [ur].[RoleId]
            WHERE [ur].[UserId] = {admin.UserId}
            """).ToListAsync(cancellationToken);
        if (!roleNames.Contains(UserRoles.Admin, StringComparer.Ordinal))
        {
            return AdminProductImageModerationStatus.Forbidden;
        }

        var session = await dbContext.Set<AuthSession>()
            .FromSqlInterpolated($"""
                SELECT * FROM [dbo].[AuthSessions] WITH (UPDLOCK, HOLDLOCK)
                WHERE [Id] = {sessionId} AND [UserId] = {admin.UserId}
                """)
            .AsNoTracking()
            .TagWith("AdminProductImageModerationSessionLock")
            .SingleOrDefaultAsync(cancellationToken);
        return session is not null && session.Role == UserRoles.Admin && session.RevokedAtUtc is null &&
               session.IdleExpiresAtUtc > now.UtcDateTime && session.AbsoluteExpiresAtUtc > now.UtcDateTime
            ? AdminProductImageModerationStatus.Moderated
            : AdminProductImageModerationStatus.Unauthorized;
    }

    private async Task<AdminProductImageModerationStatus> ValidateStoredContentAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        var content = await contentReader.ReadAsync(storageKey, cancellationToken);
        if (content.Status == ProductImageContentReadStatus.Retrieved)
        {
            if (content.Content is null || content.ContentType is not ("image/jpeg" or "image/png"))
            {
                if (content.Content is not null)
                {
                    await content.Content.DisposeAsync();
                }

                return AdminProductImageModerationStatus.Conflict;
            }

            await content.Content.DisposeAsync();
            return AdminProductImageModerationStatus.Moderated;
        }

        if (content.Content is not null)
        {
            await content.Content.DisposeAsync();
        }

        return content.Status switch
        {
            ProductImageContentReadStatus.NotFound or ProductImageContentReadStatus.StoredContentInvalid =>
                AdminProductImageModerationStatus.Conflict,
            ProductImageContentReadStatus.StorageUnavailable => AdminProductImageModerationStatus.StorageUnavailable,
            _ => AdminProductImageModerationStatus.Failed
        };
    }

    private static AdminProductImageModerationResponse Map(ProductEntity product, ProductImage image) => new(
        product.Id,
        image.Id,
        image.ModerationStatus.ToString(),
        image.RejectionReason,
        image.DisplayOrder,
        image.IsPrimary);

    private static bool IsDatabaseUnavailable(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (SqlServerAvailability.IsUnavailable(current) || current is DbException { InnerException: { } inner } &&
                SqlServerAvailability.IsUnavailable(inner))
            {
                return true;
            }
        }

        return false;
    }
}
