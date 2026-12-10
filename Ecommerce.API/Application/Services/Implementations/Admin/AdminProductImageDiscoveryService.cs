using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminProductImageDiscoveryService(ApplicationDbContext db, UserManager<ApplicationUser> users)
{
    public async Task<AdminPendingProductImagesResponse?> ListAsync(AuthenticatedJwtAccount admin,
        AdminProductImageDiscoveryQuery query, CancellationToken ct)
    {
        var role = users.NormalizeName(UserRoles.Admin);
        var authorized = await (from user in db.Users.AsNoTracking()
            join membership in db.UserRoles.AsNoTracking() on user.Id equals membership.UserId
            join roleRow in db.Roles.AsNoTracking() on membership.RoleId equals roleRow.Id
            where user.Id == admin.UserId && user.IsActive && user.TokenVersion == admin.TokenVersion && roleRow.NormalizedName == role
            select user.Id).AnyAsync(ct);
        if (!authorized) return null;
        var images = from image in db.Set<ProductImage>().AsNoTracking().TagWith("AdminProductImageDiscovery")
            join product in db.Set<ProductEntity>().AsNoTracking() on image.ProductId equals product.Id
            join supplier in db.Set<SupplierEntity>().AsNoTracking() on product.SupplierId equals supplier.Id
            join supplierAccount in db.Users.AsNoTracking() on supplier.ApplicationUserId equals supplierAccount.Id
            join category in db.Set<CategoryEntity>().AsNoTracking() on product.CategoryId equals category.Id
            select new { image, product, supplier, supplierAccount, category };
        if (query.ModerationStatus.HasValue) images = images.Where(row => row.image.ModerationStatus == query.ModerationStatus.Value);
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search)) images = images.Where(row => row.product.Name.Contains(search) || row.supplier.BusinessName.Contains(search));
        var total = await images.CountAsync(ct);
        var totalPages = total == 0 ? 0 : (int)(((long)total + query.PageSize - 1) / query.PageSize);
        var offset = ((long)query.Page - 1) * query.PageSize;
        var items = offset >= total ? [] : await images.OrderBy(row => row.image.Id).Skip((int)offset).Take(query.PageSize)
            .Select(row => new AdminPendingProductImageResponse(row.image.Id, row.product.Id, row.product.Name,
                row.supplier.Id, row.supplier.BusinessName, row.image.ModerationStatus.ToString(), row.image.DisplayOrder,
                row.image.IsPrimary, row.product.Status.ToString(), row.product.ModerationStatus.ToString(),
                row.supplier.ApprovalStatus.ToString(), row.supplierAccount.IsActive, row.category.IsActive))
            .ToArrayAsync(ct);
        return new(items, query.Page, query.PageSize, total, totalPages, query.Page > 1, query.Page < totalPages);
    }
}
