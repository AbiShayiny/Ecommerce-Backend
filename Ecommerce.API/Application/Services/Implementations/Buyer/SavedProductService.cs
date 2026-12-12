using Ecommerce_Backend.Application.DTOs.Buyer;
using Ecommerce_Backend.Application.Services.Interfaces.Buyer;
using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Buyer;

public sealed class SavedProductService(ApplicationDbContext db) : ISavedProductService
{
    public async Task<IReadOnlyList<SavedProductResponse>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var buyerId = await BuyerIdAsync(userId, cancellationToken);
        if (buyerId is null) return Array.Empty<SavedProductResponse>();
        return await BuildResponsesAsync(buyerId.Value, cancellationToken);
    }

    public async Task<SavedProductResponse?> SaveAsync(Guid userId, int productId, CancellationToken cancellationToken)
    {
        if (productId <= 0) return null;
        var buyerId = await BuyerIdAsync(userId, cancellationToken);
        if (buyerId is null) return null;
        var productExists = await PublicProductQuery().AnyAsync(product => product.Id == productId, cancellationToken);
        if (!productExists) return null;
        var saved = await db.SavedProducts.FindAsync([buyerId.Value, productId], cancellationToken);
        if (saved is null)
        {
            saved = new SavedProduct { BuyerId = buyerId.Value, ProductId = productId, SavedAtUtc = DateTime.UtcNow };
            db.SavedProducts.Add(saved);
            await db.SaveChangesAsync(cancellationToken);
        }
        var savedProducts = await BuildResponsesAsync(buyerId.Value, cancellationToken);
        return savedProducts.SingleOrDefault(item => item.ProductId == productId);
    }

    public async Task<bool> RemoveAsync(Guid userId, int productId, CancellationToken cancellationToken)
    {
        if (productId <= 0) return false;
        var buyerId = await BuyerIdAsync(userId, cancellationToken);
        if (buyerId is null) return false;
        var saved = await db.SavedProducts.FindAsync([buyerId.Value, productId], cancellationToken);
        if (saved is null) return false;
        db.SavedProducts.Remove(saved);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<IReadOnlyList<SavedProductResponse>> BuildResponsesAsync(
        int buyerId,
        CancellationToken cancellationToken)
    {
        var rows = await (
            from saved in db.SavedProducts.AsNoTracking()
            join product in PublicProductQuery() on saved.ProductId equals product.Id
            where saved.BuyerId == buyerId
            orderby saved.SavedAtUtc descending
            select new SavedProductRow(
                product.Id,
                product.Name,
                product.Brand,
                product.Price,
                product.StockQuantity > 0,
                product.WarrantyDurationMonths,
                saved.SavedAtUtc)
        ).ToListAsync(cancellationToken);

        var responses = new List<SavedProductResponse>(rows.Count);
        foreach (var row in rows)
        {
            var coverImageId = await db.Set<ProductImage>().AsNoTracking()
                .Where(image => image.ProductId == row.ProductId &&
                    image.ModerationStatus == ProductImageModerationStatus.Approved)
                .OrderByDescending(image => image.IsPrimary)
                .ThenBy(image => image.DisplayOrder)
                .ThenBy(image => image.Id)
                .Select(image => (int?)image.Id)
                .FirstOrDefaultAsync(cancellationToken);

            var reviewStats = await db.Reviews.AsNoTracking()
                .Where(review => review.ProductId == row.ProductId)
                .GroupBy(_ => 1)
                .Select(group => new ReviewStats(
                    group.Average(review => (double?)review.Rating),
                    group.Count()))
                .SingleOrDefaultAsync(cancellationToken);

            responses.Add(new SavedProductResponse(
                row.ProductId,
                row.Name,
                row.Brand,
                row.Price,
                row.IsInStock,
                row.WarrantyDurationMonths,
                row.SavedAtUtc,
                coverImageId is null ? null : $"/api/products/{row.ProductId}/images/{coverImageId.Value}",
                reviewStats?.AverageRating,
                reviewStats?.ReviewCount ?? 0));
        }

        return responses;
    }

    private IQueryable<ProductEntity> PublicProductQuery() =>
        db.Set<ProductEntity>().Where(product =>
            product.Status == ProductStatus.Published && product.ModerationStatus == ProductModerationStatus.Active &&
            db.Suppliers.Any(supplier => supplier.Id == product.SupplierId &&
                supplier.ApprovalStatus == SupplierApprovalStatus.Approved && supplier.ApplicationUser.IsActive));

    private Task<int?> BuyerIdAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Buyers.Where(buyer => buyer.ApplicationUserId == userId).Select(buyer => (int?)buyer.Id)
            .SingleOrDefaultAsync(cancellationToken);

    private sealed record SavedProductRow(
        int ProductId,
        string Name,
        string? Brand,
        decimal Price,
        bool IsInStock,
        int WarrantyDurationMonths,
        DateTime SavedAtUtc);

    private sealed record ReviewStats(double? AverageRating, int ReviewCount);
}
