using Ecommerce_Backend.Application.DTOs.Promotion;
using Ecommerce_Backend.Application.Services.Interfaces.Promotion;
using Ecommerce_Backend.Domain.Entities.Promotion;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Promotion;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Promotion;

public sealed class SponsoredPromotionService(ApplicationDbContext db) : ISponsoredPromotionService
{
    private static readonly PromotionPlanResponse[] PlanValues =
    [
        new("plan-starter-7d", "7-Day Spotlight", 7, 7500m, "Featured Sponsored Carousel placement for 7 days.", null),
        new("plan-growth-14d", "14-Day Growth Boost", 14, 13500m, "Extended Sponsored Carousel placement for 14 days.", "Popular"),
        new("plan-flagship-30d", "30-Day Flagship Showcase", 30, 24000m, "Top-tier Sponsored Carousel placement for 30 days.", "Best Value")
    ];

    public IReadOnlyList<PromotionPlanResponse> Plans => PlanValues;

    public Task<IReadOnlyList<PublicSponsoredProductResponse>> ListPublicAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var query = from promotion in db.SponsoredPromotions.AsNoTracking()
                    join product in db.Set<Domain.Entities.Product.Product>() on promotion.ProductId equals product.Id
                    join supplier in db.Suppliers on promotion.SupplierId equals supplier.Id
                    join category in db.Set<Domain.Entities.Category.Category>() on product.CategoryId equals category.Id
                    where promotion.Status == SponsoredPromotionStatus.Active &&
                        promotion.PaymentStatus == SponsoredPaymentStatus.Verified &&
                        promotion.StartAtUtc <= now && promotion.EndAtUtc >= now &&
                        product.Status == ProductStatus.Published && product.ModerationStatus == ProductModerationStatus.Active &&
                        product.StockQuantity > 0 && category.IsActive &&
                        supplier.ApprovalStatus == SupplierApprovalStatus.Approved && supplier.ApplicationUser.IsActive
                    orderby promotion.StartAtUtc descending, promotion.Id
                    select new PublicSponsoredProductResponse(
                        promotion.Id, product.Id, product.Name, product.Brand, category.Name, product.Price,
                        product.StockQuantity > 0, product.WarrantyDurationMonths, supplier.BusinessName,
                        product.Images.Where(image => image.ModerationStatus == ProductImageModerationStatus.Approved)
                            .OrderByDescending(image => image.IsPrimary).ThenBy(image => image.DisplayOrder).ThenBy(image => image.Id)
                            .Select(image => "/api/products/" + product.Id + "/images/" + image.Id).FirstOrDefault(),
                        promotion.StartAtUtc!.Value, promotion.EndAtUtc!.Value);
        return query.Take(20).ToListAsync(cancellationToken)
            .ContinueWith(task => (IReadOnlyList<PublicSponsoredProductResponse>)task.Result, cancellationToken);
    }

    public Task<IReadOnlyList<SponsoredPromotionResponse>> ListSupplierAsync(Guid userId, CancellationToken cancellationToken) =>
        ListAsync(SupplierId(userId, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<SponsoredPromotionResponse>> ListAdminAsync(CancellationToken cancellationToken) =>
        ListAsync(Task.FromResult<int?>(null), cancellationToken);

    public async Task<SponsoredPromotionResponse?> CreateAsync(Guid userId, int productId, string planId, CancellationToken cancellationToken)
    {
        var supplierId = await SupplierId(userId, cancellationToken);
        var plan = PlanValues.SingleOrDefault(item => item.Id == planId);
        if (supplierId is null || plan is null) return null;
        var eligible = await EligibleProduct(productId, supplierId.Value, cancellationToken);
        if (!eligible || await db.SponsoredPromotions.AnyAsync(item => item.ProductId == productId && item.SupplierId == supplierId &&
            (item.Status == SponsoredPromotionStatus.PendingPayment || item.Status == SponsoredPromotionStatus.PaymentVerification ||
             item.Status == SponsoredPromotionStatus.PendingApproval || item.Status == SponsoredPromotionStatus.Active), cancellationToken)) return null;
        var item = new SponsoredPromotion { Id = Guid.NewGuid(), SupplierId = supplierId.Value, ProductId = productId, PlanId = plan.Id, PlanName = plan.Name, DurationDays = plan.DurationDays, Price = plan.Price, PaymentStatus = SponsoredPaymentStatus.Unpaid, Status = SponsoredPromotionStatus.PendingPayment, RequestedAtUtc = DateTimeOffset.UtcNow };
        db.SponsoredPromotions.Add(item); await db.SaveChangesAsync(cancellationToken);
        return await FindResponse(item.Id, cancellationToken);
    }

    public async Task<SponsoredPromotionResponse?> SubmitPaymentAsync(Guid userId, Guid promotionId, SubmitSponsoredPaymentRequest request, CancellationToken cancellationToken)
    {
        var supplierId = await SupplierId(userId, cancellationToken);
        var item = supplierId is null ? null : await db.SponsoredPromotions.SingleOrDefaultAsync(p => p.Id == promotionId && p.SupplierId == supplierId, cancellationToken);
        var reference = request.PaymentReference?.Trim();
        if (item is null || item.Status != SponsoredPromotionStatus.PendingPayment || string.IsNullOrWhiteSpace(reference) || reference.Length > 200) return null;
        item.PaymentMethod = request.PaymentMethod?.Trim(); item.PaymentReference = reference; item.PaymentReceiptName = request.PaymentReceiptName?.Trim(); item.PaymentStatus = SponsoredPaymentStatus.Submitted; item.Status = SponsoredPromotionStatus.PaymentVerification;
        await db.SaveChangesAsync(cancellationToken); return await FindResponse(item.Id, cancellationToken);
    }

    public async Task<SponsoredPromotionResponse?> VerifyPaymentAsync(Guid promotionId, CancellationToken cancellationToken)
    {
        var item = await db.SponsoredPromotions.SingleOrDefaultAsync(p => p.Id == promotionId, cancellationToken);
        if (item is null || item.Status != SponsoredPromotionStatus.PaymentVerification) return null;
        item.PaymentStatus = SponsoredPaymentStatus.Verified; item.PaymentVerifiedAtUtc = DateTimeOffset.UtcNow; item.Status = SponsoredPromotionStatus.PendingApproval;
        await db.SaveChangesAsync(cancellationToken); return await FindResponse(item.Id, cancellationToken);
    }

    public async Task<SponsoredPromotionResponse?> ApproveAsync(Guid adminUserId, Guid promotionId, CancellationToken cancellationToken)
    {
        var item = await db.SponsoredPromotions.SingleOrDefaultAsync(p => p.Id == promotionId, cancellationToken);
        if (item is null || item.Status != SponsoredPromotionStatus.PendingApproval || item.PaymentStatus != SponsoredPaymentStatus.Verified || !await EligibleProduct(item.ProductId, item.SupplierId, cancellationToken)) return null;
        var now = DateTimeOffset.UtcNow; item.Status = SponsoredPromotionStatus.Active; item.StartAtUtc = now; item.EndAtUtc = now.AddDays(item.DurationDays); item.ReviewedByUserId = adminUserId; item.ReviewedAtUtc = now;
        await db.SaveChangesAsync(cancellationToken); return await FindResponse(item.Id, cancellationToken);
    }

    public async Task<SponsoredPromotionResponse?> RejectAsync(Guid adminUserId, Guid promotionId, string reason, CancellationToken cancellationToken)
    {
        var item = await db.SponsoredPromotions.SingleOrDefaultAsync(p => p.Id == promotionId, cancellationToken);
        var normalized = reason?.Trim();
        if (item is null || string.IsNullOrWhiteSpace(normalized) || normalized.Length > 1000 || item.Status is SponsoredPromotionStatus.Active or SponsoredPromotionStatus.Expired) return null;
        item.Status = SponsoredPromotionStatus.Rejected; item.RejectionReason = normalized; item.ReviewedByUserId = adminUserId; item.ReviewedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken); return await FindResponse(item.Id, cancellationToken);
    }

    private async Task<IReadOnlyList<SponsoredPromotionResponse>> ListAsync(Task<int?> supplierIdTask, CancellationToken cancellationToken)
    {
        var supplierId = await supplierIdTask;
        var query = from promotion in db.SponsoredPromotions.AsNoTracking()
                    join supplier in db.Suppliers on promotion.SupplierId equals supplier.Id
                    where supplierId == null || promotion.SupplierId == supplierId
                    orderby promotion.RequestedAtUtc descending
                    select new SponsoredPromotionResponse(promotion.Id, promotion.ProductId, promotion.SupplierId, supplier.BusinessName, promotion.PlanId, promotion.PlanName, promotion.DurationDays, promotion.Price, promotion.PaymentStatus, promotion.Status, promotion.PaymentMethod, promotion.PaymentReference, promotion.PaymentReceiptName, promotion.RequestedAtUtc, promotion.PaymentVerifiedAtUtc, promotion.StartAtUtc, promotion.EndAtUtc, promotion.RejectionReason);
        return await query.ToListAsync(cancellationToken);
    }

    private async Task<SponsoredPromotionResponse?> FindResponse(Guid id, CancellationToken cancellationToken) => (await ListAsync(Task.FromResult<int?>(null), cancellationToken)).SingleOrDefault(item => item.Id == id);

    private Task<int?> SupplierId(Guid userId, CancellationToken cancellationToken) => db.Suppliers.Where(supplier => supplier.ApplicationUserId == userId && supplier.ApprovalStatus == SupplierApprovalStatus.Approved && supplier.ApplicationUser.IsActive).Select(supplier => (int?)supplier.Id).SingleOrDefaultAsync(cancellationToken);

    private Task<bool> EligibleProduct(int productId, int supplierId, CancellationToken cancellationToken) => db.Set<ProductEntity>().AnyAsync(product => product.Id == productId && product.SupplierId == supplierId && product.Status == ProductStatus.Published && product.ModerationStatus == ProductModerationStatus.Active && product.StockQuantity > 0 && product.Images.Any(image => image.ModerationStatus == ProductImageModerationStatus.Approved) && db.Set<CategoryEntity>().Any(category => category.Id == product.CategoryId && category.IsActive), cancellationToken);
}
