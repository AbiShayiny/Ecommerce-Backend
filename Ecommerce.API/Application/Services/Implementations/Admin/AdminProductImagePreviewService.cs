using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminProductImagePreviewService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    IProductRepository products,
    IProductImageContentReader contentReader,
    ILogger<AdminProductImagePreviewService> logger) : IAdminProductImagePreviewService
{
    public async Task<AdminProductImagePreviewResult> RetrieveAsync(
        AuthenticatedJwtAccount admin,
        int productId,
        int imageId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        cancellationToken.ThrowIfCancellationRequested();

        if (admin.UserId == Guid.Empty || admin.TokenVersion < 0)
        {
            return new(AdminProductImagePreviewStatus.Unauthorized);
        }

        if (productId <= 0 || imageId <= 0)
        {
            return new(AdminProductImagePreviewStatus.NotFound);
        }

        try
        {
            // JWT middleware validates the current session. Recheck account activity, token version,
            // and the database role immediately before looking up private image content.
            var normalizedAdminRole = userManager.NormalizeName(UserRoles.Admin);
            var isCurrentAdmin = await (
                from user in dbContext.Users.AsNoTracking()
                join membership in dbContext.UserRoles.AsNoTracking() on user.Id equals membership.UserId
                join role in dbContext.Roles.AsNoTracking() on membership.RoleId equals role.Id
                where user.Id == admin.UserId && user.IsActive && user.TokenVersion == admin.TokenVersion &&
                    role.NormalizedName == normalizedAdminRole
                select user.Id).AnyAsync(cancellationToken);

            if (!isCurrentAdmin)
            {
                return new(AdminProductImagePreviewStatus.Unauthorized);
            }

            var storageKey = await products.GetAdminImageStorageKeyAsync(
                productId, imageId, cancellationToken);
            if (storageKey is null)
            {
                return new(AdminProductImagePreviewStatus.NotFound);
            }

            var content = await contentReader.ReadAsync(storageKey, cancellationToken);
            return content.Status switch
            {
                ProductImageContentReadStatus.Retrieved => new(
                    AdminProductImagePreviewStatus.Retrieved, content.Content, content.ContentType),
                ProductImageContentReadStatus.NotFound => new(AdminProductImagePreviewStatus.NotFound),
                ProductImageContentReadStatus.StorageUnavailable => new(AdminProductImagePreviewStatus.StorageUnavailable),
                ProductImageContentReadStatus.StoredContentInvalid => new(AdminProductImagePreviewStatus.StoredContentInvalid),
                ProductImageContentReadStatus.Failed => new(AdminProductImagePreviewStatus.Failed),
                _ => new(AdminProductImagePreviewStatus.Failed)
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure) when (IsDatabaseUnavailable(failure))
        {
            logger.LogWarning(failure,
                "Admin Product Image preview authorization data is temporarily unavailable.");
            return new(AdminProductImagePreviewStatus.DatabaseUnavailable);
        }
        catch (Exception failure)
        {
            logger.LogError(
                "Admin Product Image preview failed. Failure type {FailureType}.",
                failure.GetType().Name);
            return new(AdminProductImagePreviewStatus.Failed);
        }
    }

    private static bool IsDatabaseUnavailable(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (SqlServerAvailability.IsUnavailable(current))
            {
                return true;
            }
        }

        return false;
    }
}
