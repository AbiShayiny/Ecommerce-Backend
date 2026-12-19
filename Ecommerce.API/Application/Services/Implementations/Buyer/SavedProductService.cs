using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Review;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Buyer;

public sealed record SavedProductResponse(
    int ProductId,
    string Name,
    string? Brand,
    decimal Price,
    bool IsInStock,
    int WarrantyDurationMonths,
    DateTimeOffset SavedAtUtc,
    string? ImageUrl,
    decimal? AverageRating,
    int ReviewCount);

public enum SaveProductOutcome
{
    Saved,
    ProductUnavailable
}

/// <summary>
/// Buyer wish list. Only products that are currently published, active and owned by an
/// approved Supplier can be saved or are returned in the list.
/// </summary>
public sealed class SavedProductService(ApplicationDbContext db, TimeProvider clock)
{
    public const int MaximumSavedProducts = 200;

    public async Task<IReadOnlyList<SavedProductResponse>> ListAsync(Guid buyerUserId, CancellationToken cancellationToken) =>
        await Project(db.Set<SavedProduct>().AsNoTracking().Where(saved => saved.BuyerUserId == buyerUserId))
            .ToListAsync(cancellationToken);

    public async Task<(SaveProductOutcome Outcome, SavedProductResponse? Product)> SaveAsync(
        Guid buyerUserId, int productId, CancellationToken cancellationToken)
    {
        if (productId <= 0 || !await VisibleProducts().AnyAsync(product => product.Id == productId, cancellationToken))
        {
            return (SaveProductOutcome.ProductUnavailable, null);
        }

        var existing = await db.Set<SavedProduct>()
            .AnyAsync(saved => saved.BuyerUserId == buyerUserId && saved.ProductId == productId, cancellationToken);
        if (!existing)
        {
            var count = await db.Set<SavedProduct>().CountAsync(saved => saved.BuyerUserId == buyerUserId, cancellationToken);
            if (count >= MaximumSavedProducts)
            {
                var oldest = await db.Set<SavedProduct>().Where(saved => saved.BuyerUserId == buyerUserId)
                    .OrderBy(saved => saved.SavedAtUtc).FirstAsync(cancellationToken);
                db.Remove(oldest);
            }

            db.Add(new SavedProduct(buyerUserId, productId, clock.GetUtcNow()));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // A concurrent request saved the same product; the PUT is idempotent.
                db.ChangeTracker.Clear();
            }
        }

        var response = await Project(db.Set<SavedProduct>().AsNoTracking()
                .Where(saved => saved.BuyerUserId == buyerUserId && saved.ProductId == productId))
            .SingleOrDefaultAsync(cancellationToken);
        return response is null ? (SaveProductOutcome.ProductUnavailable, null) : (SaveProductOutcome.Saved, response);
    }

    public async Task RemoveAsync(Guid buyerUserId, int productId, CancellationToken cancellationToken) =>
        await db.Set<SavedProduct>()
            .Where(saved => saved.BuyerUserId == buyerUserId && saved.ProductId == productId)
            .ExecuteDeleteAsync(cancellationToken);

    private IQueryable<ProductEntity> VisibleProducts() =>
        db.Set<ProductEntity>().AsNoTracking().Where(product =>
            product.Status == ProductStatus.Published &&
            product.ModerationStatus == ProductModerationStatus.Active &&
            db.Suppliers.Any(supplier => supplier.Id == product.SupplierId &&
                supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                supplier.ApplicationUser.IsActive));

    private IQueryable<SavedProductResponse> Project(IQueryable<SavedProduct> saved) =>
        from entry in saved
        join product in VisibleProducts() on entry.ProductId equals product.Id
        orderby entry.SavedAtUtc descending
        select new SavedProductResponse(
            product.Id,
            product.Name,
            product.Brand,
            product.Price,
            product.StockQuantity > 0,
            product.WarrantyDurationMonths,
            entry.SavedAtUtc,
            product.Images
                .Where(image => image.ModerationStatus == ProductImageModerationStatus.Approved)
                .OrderByDescending(image => image.IsPrimary)
                .ThenBy(image => image.DisplayOrder)
                .ThenBy(image => image.Id)
                .Select(image => "/api/products/" + product.Id + "/images/" + image.Id)
                .FirstOrDefault(),
            db.Reviews.Where(review => review.ProductId == product.Id &&
                    review.ModerationStatus == ReviewModerationStatus.Approved)
                .Select(review => (decimal?)review.Rating).Average(),
            db.Reviews.Count(review => review.ProductId == product.Id &&
                review.ModerationStatus == ReviewModerationStatus.Approved));
}
