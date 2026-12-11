using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminPendingProductImagesService(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager) : IAdminPendingProductImagesService
{
    public async Task<AdminPendingProductImagesResponse?> ListAsync(
        AuthenticatedJwtAccount admin,
        AdminPendingProductImagesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (admin.UserId == Guid.Empty || admin.TokenVersion < 0)
        {
            return null;
        }

        // The JWT event already validates the active account and token version. Recheck these
        // together with current role membership so state changes before this read also fail closed.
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
            return null;
        }

        var pendingImages = dbContext.Set<ProductImage>()
            .AsNoTracking()
            .TagWith("AdminPendingProductImages")
            .Where(image => image.ModerationStatus == ProductImageModerationStatus.Pending);

        var totalCount = await pendingImages.CountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        var totalPages = totalCount == 0
            ? 0
            : (int)(((long)totalCount + query.PageSize - 1) / query.PageSize);

        if (offset >= totalCount)
        {
            return new AdminPendingProductImagesResponse(
                [], query.Page, query.PageSize, totalCount, totalPages,
                query.Page > 1, query.Page < totalPages);
        }

        var pageImages =
            from image in pendingImages
            join product in dbContext.Set<ProductEntity>().AsNoTracking()
                on image.ProductId equals product.Id
            join supplier in dbContext.Set<SupplierEntity>().AsNoTracking()
                on product.SupplierId equals supplier.Id
            join supplierAccount in dbContext.Users.AsNoTracking()
                on supplier.ApplicationUserId equals supplierAccount.Id
            join category in dbContext.Set<CategoryEntity>().AsNoTracking()
                on product.CategoryId equals category.Id
            orderby image.Id
            select new AdminPendingProductImageResponse(
                image.Id,
                product.Id,
                product.Name,
                supplier.Id,
                supplier.BusinessName,
                image.ModerationStatus.ToString(),
                image.DisplayOrder,
                image.IsPrimary,
                product.Status.ToString(),
                product.ModerationStatus.ToString(),
                supplier.ApprovalStatus.ToString(),
                supplierAccount.IsActive,
                category.IsActive);

        var items = await pageImages
            .Skip((int)offset)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new AdminPendingProductImagesResponse(
            items,
            query.Page,
            query.PageSize,
            totalCount,
            totalPages,
            query.Page > 1,
            query.Page < totalPages);
    }
}
