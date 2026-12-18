using System.Data;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

public sealed class ProductImageService(
    IProductRepository repository,
    ApplicationDbContext dbContext,
    ICategoryService categories,
    ISupplierIdentityDocumentStorage storage,
        ISupplierIdentityDocumentContentValidator contentValidator) : IProductImageService
{
    public async Task<ProductImageUploadResult> UploadImageAsync(
        int productId, AuthenticatedJwtAccount account, UploadProductImageRequest request,
        CancellationToken cancellationToken)
    {
        var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
        if (supplierId is null)
        {
            return new(ProductImageUploadStatus.Forbidden);
        }

        if (request.File is null)
        {
            return new(ProductImageUploadStatus.InvalidFile);
        }

        await using var source = request.File.OpenReadStream();
        var extension = Path.GetExtension(request.File.FileName);
        var validation = await contentValidator.ValidateStreamAsync(source, extension, cancellationToken);
        if (validation.Outcome != SupplierIdentityDocumentContentValidationOutcome.ValidDocument)
        {
            return new(ProductImageUploadStatus.InvalidFile);
        }

        if (source.CanSeek)
        {
            source.Position = 0;
        }

        var storageKey = await storage.StageAsync(source, cancellationToken);
        var committed = false;
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);
            var product = await repository.GetOwnedProductForUpdateAsync(
                productId, supplierId.Value, cancellationToken);
            if (product is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new(ProductImageUploadStatus.NotFound);
            }

            if (!product.CanAddImage())
            {
                await transaction.RollbackAsync(cancellationToken);
                return new(ProductImageUploadStatus.LimitReached);
            }

            var image = new ProductImage(storageKey);
            if (!product.TryAddImage(image))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new(ProductImageUploadStatus.InvalidFile);
            }

            dbContext.Set<ProductImage>().Add(image);
            await dbContext.SaveChangesAsync(cancellationToken);
            await storage.PromoteAsync(storageKey, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            committed = true;
            return new(ProductImageUploadStatus.Uploaded, ProductImageMapper.MapSupplierImage(product.Id, image));
        }
        finally
        {
            if (!committed)
            {
                try { await storage.DeleteStagedAsync(storageKey, CancellationToken.None); } catch { }
                try { await storage.DeleteAsync(storageKey, CancellationToken.None); } catch { }
            }
        }
    }

    public async Task<ProductImageMutationResult> DeleteImageAsync(
        int productId, int imageId, AuthenticatedJwtAccount account, CancellationToken cancellationToken)
    {
        var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
        if (supplierId is null)
        {
            return new(ProductImageMutationStatus.Forbidden);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var product = await repository.GetOwnedProductForUpdateAsync(productId, supplierId.Value, cancellationToken);
        if (product is null)
        {
            return new(ProductImageMutationStatus.NotFound);
        }

        if (!product.TryRemoveImage(imageId, out var removed) || removed is null)
        {
            return new(ProductImageMutationStatus.InvalidOperation);
        }

        var storageKey = removed.StorageKey;
        dbContext.Set<ProductImage>().Remove(removed);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await storage.DeleteAsync(storageKey, CancellationToken.None);
        return new(ProductImageMutationStatus.Updated, ProductImageMapper.MapSupplierImages(product));
    }

    public async Task<ProductImageMutationResult> ReorderImagesAsync(
        int productId, ReorderProductImagesRequest request, AuthenticatedJwtAccount account,
        CancellationToken cancellationToken)
    {
        var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
        if (supplierId is null)
        {
            return new(ProductImageMutationStatus.Forbidden);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var product = await repository.GetOwnedProductForUpdateAsync(productId, supplierId.Value, cancellationToken);
        if (product is null)
        {
            return new(ProductImageMutationStatus.NotFound);
        }

        if (!product.TryReorderImages(request.ImageIds))
        {
            return new(ProductImageMutationStatus.InvalidOperation);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(ProductImageMutationStatus.Updated, ProductImageMapper.MapSupplierImages(product));
    }

    public async Task<ProductImageReadResult> GetOwnedImageAsync(
        int productId, int imageId, AuthenticatedJwtAccount account, CancellationToken cancellationToken)
    {
        var supplierId = await ResolveEligibleSupplierAsync(account, cancellationToken);
        if (supplierId is null)
        {
            return new(ProductImageReadStatus.Forbidden);
        }

        var product = await repository.GetOwnedProductForImageManagementAsync(productId, supplierId.Value, cancellationToken);
        var image = product?.Images.SingleOrDefault(candidate => candidate.Id == imageId);
        return image is null
            ? new(ProductImageReadStatus.NotFound)
            : new(ProductImageReadStatus.Found, image.StorageKey);
    }

    public async Task<ProductImageReadResult> GetPublicImageAsync(
        int productId, int imageId, CancellationToken cancellationToken)
    {
        var eligibleCategories = await categories.ListPublicAsync(cancellationToken);
        var image = await repository.GetPublishedImageAsync(
            productId, imageId, eligibleCategories.Select(category => category.Id).ToArray(), cancellationToken);
        return image is null
            ? new(ProductImageReadStatus.NotFound)
            : new(ProductImageReadStatus.Found, image.StorageKey);
    }

    private async Task<int?> ResolveEligibleSupplierAsync(
        AuthenticatedJwtAccount account, CancellationToken cancellationToken)
    {
        var accountEligible = await dbContext.Users.AnyAsync(user =>
            user.Id == account.UserId && user.IsActive && user.TokenVersion == account.TokenVersion &&
            (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd < DateTimeOffset.UtcNow),
            cancellationToken);
        if (!accountEligible)
        {
            return null;
        }

        var roles = await (from membership in dbContext.UserRoles
                           join role in dbContext.Roles on membership.RoleId equals role.Id
                           where membership.UserId == account.UserId
                           select role.Name).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
        {
            return null;
        }

        return await dbContext.Suppliers
            .Where(supplier => supplier.ApplicationUserId == account.UserId &&
                supplier.ApprovalStatus == SupplierApprovalStatus.Approved)
            .Select(supplier => (int?)supplier.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
