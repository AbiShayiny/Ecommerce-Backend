using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

internal static class SupplierBiddingOpportunityQueries
{
    public static IQueryable<int?> ApprovedActiveSupplierId(ApplicationDbContext db, Guid userId) =>
        db.Suppliers.AsNoTracking()
            .Where(supplier => supplier.ApplicationUserId == userId &&
                supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                supplier.ApplicationUser.IsActive)
            .Select(supplier => (int?)supplier.Id);

    public static IQueryable<int> EligibleCategoryIds(ApplicationDbContext db, int supplierId)
    {
        var selectedCategoryIds = db.Set<SupplierCategory>().AsNoTracking()
            .Where(selection => selection.SupplierId == supplierId)
            .Select(selection => selection.CategoryId);
        return db.Set<CategoryEntity>().AsNoTracking()
            .Where(category => selectedCategoryIds.Contains(category.Id) &&
                category.ParentId != null && category.IsActive &&
                category.ParentCategory != null && category.ParentCategory.IsActive &&
                ((category.ParentCategory.ParentId == null &&
                  category.ParentCategory.Code == CategoryEntity.ElectronicsCode) ||
                 (category.ParentCategory.ParentId != null &&
                  category.ParentCategory.ParentCategory != null &&
                  category.ParentCategory.ParentCategory.IsActive &&
                  category.ParentCategory.ParentCategory.ParentId == null &&
                  category.ParentCategory.ParentCategory.Code == CategoryEntity.ElectronicsCode)))
            .Select(category => category.Id);
    }

    public static IQueryable<BiddingRequest> CurrentlyOpenRequests(
        ApplicationDbContext db, DateTimeOffset nowUtc) =>
        db.Set<BiddingRequest>().AsNoTracking()
            .Where(request =>
                (request.Status == BiddingRequestStatus.Open || request.Status == BiddingRequestStatus.Scheduled) &&
                request.StartAtUtc <= nowUtc && request.EndAtUtc > nowUtc);
}