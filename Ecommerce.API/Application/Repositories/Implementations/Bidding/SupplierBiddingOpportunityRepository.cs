using System.Data;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class SupplierBiddingOpportunityRepository(ApplicationDbContext db)
    : ISupplierBiddingOpportunityRepository
{
    public async Task<SupplierBiddingOpportunityPage?> ListAsync(
        Guid applicationUserId, SupplierBiddingOpportunityQuery query,
        DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var supplierId = await FindApprovedActiveSupplierIdAsync(applicationUserId, cancellationToken);
        if (supplierId is null)
        {
            return null;
        }

        var eligibleCategoryIds = GetEligibleCategoryIds(supplierId.Value);
        var matchingCategoryIds = query.CategoryId is int requestedCategoryId
            ? eligibleCategoryIds.Where(categoryId => categoryId == requestedCategoryId)
            : eligibleCategoryIds;

        var opportunities = GetCurrentlyOpenRequests(nowUtc)
            .Where(request => request.Items.Any(item => matchingCategoryIds.Contains(item.CategoryId)));

        var totalCount = await opportunities.CountAsync(cancellationToken);
        var offset = (int)(((long)query.Page - 1) * query.PageSize);
        var page = await opportunities
            .OrderBy(request => request.EndAtUtc)
            .ThenBy(request => request.Id)
            .Skip(offset)
            .Take(query.PageSize)
            .Select(request => new OpportunityHeader(
                request.Id, request.StartAtUtc, request.EndAtUtc))
            .ToListAsync(cancellationToken);

        var itemsByRequestId = new Dictionary<long, List<SupplierBiddingOpportunityItemResponse>>();
        var requestIds = page.Select(request => request.Id).ToArray();
        if (requestIds.Length > 0)
        {
            var matchingItems = await (
                from item in db.BiddingRequestItems.AsNoTracking()
                join category in db.Set<CategoryEntity>().AsNoTracking()
                    on item.CategoryId equals category.Id
                where requestIds.Contains(item.BiddingRequestId) &&
                    matchingCategoryIds.Contains(item.CategoryId)
                orderby item.BiddingRequestId, item.DisplayOrder, item.Id
                select new
                {
                    item.BiddingRequestId,
                    Response = new SupplierBiddingOpportunityItemResponse(
                        item.Id, item.CategoryId, category.Name, item.Quantity)
                })
                .ToListAsync(cancellationToken);

            foreach (var row in matchingItems)
            {
                if (!itemsByRequestId.TryGetValue(row.BiddingRequestId, out var requestItems))
                {
                    requestItems = [];
                    itemsByRequestId.Add(row.BiddingRequestId, requestItems);
                }

                requestItems.Add(row.Response);
            }
        }

        var responses = page.Select(request => new SupplierBiddingOpportunityResponse(
            request.Id, BiddingRequestStatus.Open,
            request.StartAtUtc!.Value, request.EndAtUtc!.Value,
            itemsByRequestId.GetValueOrDefault(request.Id) ?? []))
            .ToArray();
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)query.PageSize);

        await transaction.CommitAsync(cancellationToken);
        return new SupplierBiddingOpportunityPage(
            responses, query.Page, query.PageSize, totalCount, totalPages);
    }

    public async Task<SupplierBiddingOpportunityDetailResponse?> GetByIdAsync(
        Guid applicationUserId, long opportunityId,
        DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        if (opportunityId <= 0)
        {
            return null;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var supplierId = await FindApprovedActiveSupplierIdAsync(applicationUserId, cancellationToken);
        if (supplierId is null)
        {
            return null;
        }

        var eligibleCategoryIds = GetEligibleCategoryIds(supplierId.Value);
        var opportunity = await GetCurrentlyOpenRequests(nowUtc)
            .Where(request => request.Id == opportunityId &&
                request.Items.Any(item => eligibleCategoryIds.Contains(item.CategoryId)))
            .Select(request => new OpportunityHeader(
                request.Id, request.StartAtUtc, request.EndAtUtc))
            .SingleOrDefaultAsync(cancellationToken);

        if (opportunity is null)
        {
            return null;
        }

        var matchingItems = await (
            from item in db.BiddingRequestItems.AsNoTracking()
            join category in db.Set<CategoryEntity>().AsNoTracking()
                on item.CategoryId equals category.Id
            where item.BiddingRequestId == opportunity.Id &&
                eligibleCategoryIds.Contains(item.CategoryId)
            orderby item.DisplayOrder, item.Id
            select new SupplierBiddingOpportunityItemResponse(
                item.Id, item.CategoryId, category.Name, item.Quantity))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new SupplierBiddingOpportunityDetailResponse(
            opportunity.Id, BiddingRequestStatus.Open,
            opportunity.StartAtUtc!.Value, opportunity.EndAtUtc!.Value,
            matchingItems);
    }

    private Task<int?> FindApprovedActiveSupplierIdAsync(
        Guid applicationUserId, CancellationToken cancellationToken) =>
        db.Suppliers.AsNoTracking()
            .Where(supplier => supplier.ApplicationUserId == applicationUserId &&
                supplier.ApprovalStatus == SupplierApprovalStatus.Approved &&
                supplier.ApplicationUser.IsActive)
            .Select(supplier => (int?)supplier.Id)
            .SingleOrDefaultAsync(cancellationToken);

    private IQueryable<int> GetEligibleCategoryIds(int supplierId)
    {
        var selectedCategoryIds = db.Set<SupplierCategory>().AsNoTracking()
            .Where(selection => selection.SupplierId == supplierId)
            .Select(selection => selection.CategoryId);
        return db.Set<CategoryEntity>().AsNoTracking()
            .Where(category => selectedCategoryIds.Contains(category.Id) &&
                category.ParentId != null && category.IsActive &&
                category.ParentCategory != null && category.ParentCategory.IsActive &&
                category.ParentCategory.ParentId != null &&
                category.ParentCategory.ParentCategory != null &&
                category.ParentCategory.ParentCategory.IsActive &&
                category.ParentCategory.ParentCategory.ParentId == null &&
                category.ParentCategory.ParentCategory.Code == CategoryEntity.ElectronicsCode)
            .Select(category => category.Id);
    }

    private IQueryable<BiddingRequest> GetCurrentlyOpenRequests(DateTimeOffset nowUtc) =>
        db.BiddingRequests.AsNoTracking()
            .Where(request =>
                (request.Status == BiddingRequestStatus.Open || request.Status == BiddingRequestStatus.Scheduled) &&
                request.StartAtUtc <= nowUtc && request.EndAtUtc > nowUtc);

    private sealed record OpportunityHeader(
        long Id, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc);
}
