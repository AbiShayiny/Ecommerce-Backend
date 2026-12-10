using Ecommerce_Backend.Application.DTOs.Admin;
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

namespace Ecommerce_Backend.Application.Services.Implementations.Admin;

public sealed class AdminProductModerationDiscoveryService(ApplicationDbContext db, UserManager<ApplicationUser> users)
{
    public async Task<AdminProductModerationPage?> ListAsync(AuthenticatedJwtAccount admin,
        AdminProductModerationDiscoveryQuery query, CancellationToken ct)
    {
        var normalizedRole = users.NormalizeName(UserRoles.Admin);
        var authorized = await (from user in db.Users.AsNoTracking()
            join membership in db.UserRoles.AsNoTracking() on user.Id equals membership.UserId
            join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.Id == admin.UserId && user.IsActive && user.TokenVersion == admin.TokenVersion && role.NormalizedName == normalizedRole
            select user.Id).AnyAsync(ct);
        if (!authorized) return null;

        var products = from product in db.Set<ProductEntity>().AsNoTracking().TagWith("AdminProductModerationDiscovery")
            join supplier in db.Set<SupplierEntity>().AsNoTracking() on product.SupplierId equals supplier.Id
            join account in db.Users.AsNoTracking() on supplier.ApplicationUserId equals account.Id
            join category in db.Set<Ecommerce_Backend.Domain.Entities.Category.Category>().AsNoTracking() on product.CategoryId equals category.Id
            select new { product, supplier, account, category };
        if (query.ProductStatus.HasValue) products = products.Where(row => row.product.Status == query.ProductStatus.Value);
        if (query.ModerationStatus.HasValue) products = products.Where(row => row.product.ModerationStatus == query.ModerationStatus.Value);
        if (query.SupplierStatus.HasValue) products = products.Where(row => row.supplier.ApprovalStatus == query.SupplierStatus.Value);
        if (query.CategoryId.HasValue) products = products.Where(row => row.product.CategoryId == query.CategoryId.Value);
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search)) products = products.Where(row => row.product.Name.Contains(search) || row.supplier.BusinessName.Contains(search));
        var total = await products.CountAsync(ct);
        var totalPages = total == 0 ? 0 : (int)(((long)total + query.PageSize - 1) / query.PageSize);
        var offset = ((long)query.Page - 1) * query.PageSize;
        var items = offset >= total ? [] : await products.OrderBy(row => row.product.Id).Skip((int)offset).Take(query.PageSize)
            .Select(row => new AdminProductModerationItem(row.product.Id, row.product.Name, row.product.CategoryId,
                row.category.Name, row.product.Price, row.product.StockQuantity, row.product.Status.ToString(),
                row.product.ModerationStatus.ToString(), row.product.SuspensionReason,
                row.product.Images.Count(image => image.ModerationStatus == ProductImageModerationStatus.Pending),
                row.product.Images.Count(image => image.ModerationStatus == ProductImageModerationStatus.Approved),
                row.product.Images.Count(image => image.ModerationStatus == ProductImageModerationStatus.Rejected),
                row.supplier.Id, row.supplier.BusinessName, row.supplier.ApprovalStatus.ToString(), row.account.IsActive))
            .ToArrayAsync(ct);
        return new(items, query.Page, query.PageSize, total, totalPages, query.Page > 1, query.Page < totalPages);
    }
}
