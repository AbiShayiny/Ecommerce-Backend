using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed class AdminBiddingReadService(ApplicationDbContext db, IBiddingRequestRepository repository, TimeProvider clock)
{
    public async Task<AdminBiddingRequestPage> ListAsync(AdminBiddingListQuery query, CancellationToken ct)
    {
        await using var transaction = await repository.BeginWriteAsync(ct);
        var now = clock.GetUtcNow().ToUniversalTime();
        var rows = StatusRows(query, now);
        if (query.RequestId is { } id)
            rows = rows.Where(row => row.Request.Id == id);
        if (query.BuyerId is { } buyerId)
            rows = rows.Where(row => row.Request.BuyerId == buyerId);
        if (query.Status is { } status)
            rows = rows.Where(row => row.Status == status);
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
            rows = rows.Where(row => row.Request.Title.Contains(search));

        var count = await rows.LongCountAsync(ct);
        var requests = await (
            from row in rows
            join buyer in db.Buyers on row.Request.BuyerId equals buyer.Id
            orderby row.Request.CreatedAtUtc descending, row.Request.Id descending
            select new AdminBiddingRequestSummary(row.Request.Id, buyer.Id, buyer.FullName, row.Request.Title, row.Status,
                row.Request.CreatedAtUtc, row.Request.PublishedAtUtc, row.Request.StartAtUtc, row.Request.EndAtUtc,
                db.SupplierBids.Count(bid => bid.BiddingRequestId == row.Request.Id && bid.Status == SupplierBidStatus.Active),
                db.SupplierBids.Count(bid => bid.BiddingRequestId == row.Request.Id && bid.Status == SupplierBidStatus.Withdrawn),
                db.BiddingAwards.Where(award => award.BiddingRequestId == row.Request.Id).Select(award => (Guid?)award.Id).SingleOrDefault()))
            .Skip((int)(((long)query.Page - 1) * query.PageSize)).Take(query.PageSize).ToArrayAsync(ct);
        await transaction.CommitAsync(ct);
        return new(now, query.Page, query.PageSize, count, requests);
    }

    public async Task<AdminBiddingRequestDetails?> DetailsAsync(long id, CancellationToken ct)
    {
        await using var transaction = await repository.BeginWriteAsync(ct);
        var row = await repository.FindLifecycleAsync(null, id, ct);
        if (row is null)
            return null;

        var request = row.Request;
        var now = clock.GetUtcNow().ToUniversalTime();
        var buyerName = await db.Buyers.Where(buyer => buyer.Id == request.BuyerId).Select(buyer => buyer.FullName).SingleAsync(ct);
        var items = await db.BiddingRequestItems.AsNoTracking().Where(item => item.BiddingRequestId == id)
            .OrderBy(item => item.DisplayOrder).ThenBy(item => item.Id)
            .Select(item => new BiddingComparisonRequirement(item.Id, item.ProductName, item.CategoryId,
                item.Quantity, item.Specifications, item.TargetBudget)).ToArrayAsync(ct);
        var quotes = await (from bid in db.SupplierBids.AsNoTracking()
            join supplier in db.Suppliers on bid.SupplierId equals supplier.Id
            where bid.BiddingRequestId == id
            orderby bid.Id descending
            select new AdminBiddingQuotation(bid.Id, supplier.Id, supplier.BusinessName, bid.Status,
                bid.CurrentRevisionNumber, bid.TotalAmount, bid.CreatedAtUtc, bid.WithdrawnAtUtc)).Take(50).ToArrayAsync(ct);
        var extensions = await db.BiddingExtensions.AsNoTracking().Where(extension => extension.BiddingRequestId == id)
            .OrderByDescending(extension => extension.ExtensionNumber).Take(100)
            .Select(extension => new AdminBiddingExtension(extension.ExtensionNumber, extension.PreviousEndAtUtc,
                extension.NewEndAtUtc, extension.ExtensionMinutes, extension.Reason, extension.CreatedAtUtc)).ToArrayAsync(ct);
        var award = await db.BiddingAwards.AsNoTracking().Where(award => award.BiddingRequestId == id)
            .Include(award => award.Items).Include(award => award.Orders).AsSplitQuery().SingleOrDefaultAsync(ct);
        await transaction.CommitAsync(ct);
        return new(request.BuyerId, buyerName, request.Title, request.DeliveryLocation, request.TargetBudget, request.CancellationReason,
            items, BiddingRequestService.ToLifecycle(row, now), extensions, quotes,
            award is null ? null : BiddingRequestService.ToAwardResponse(award));
    }

    public async Task<AdminBiddingDashboard> DashboardAsync(AdminBiddingDateRange query, CancellationToken ct)
    {
        await using var transaction = await repository.BeginWriteAsync(ct);
        var now = clock.GetUtcNow().ToUniversalTime();
        var counts = await StatusRows(query, now).GroupBy(row => row.Status)
            .Select(group => new { Status = group.Key, Count = group.LongCount() }).ToDictionaryAsync(row => row.Status, row => row.Count, ct);
        var requestIds = FilterDates(query).Select(request => request.Id);
        var bids = await db.SupplierBids.Where(bid => requestIds.Contains(bid.BiddingRequestId)).GroupBy(bid => bid.Status)
            .Select(group => new { Status = group.Key, Count = group.LongCount() }).ToDictionaryAsync(row => row.Status, row => row.Count, ct);
        var awards = db.BiddingAwards.Where(award => requestIds.Contains(award.BiddingRequestId));
        var orders = await db.BiddingOrderLinks.LongCountAsync(link => awards.Any(award => award.Id == link.BiddingAwardId), ct);
        var totals = await awards.GroupBy(award => award.Currency).OrderBy(group => group.Key)
            .Select(group => new AdminBiddingMerchandiseTotal(group.Key, group.Sum(award => award.MerchandiseTotal)))
            .ToArrayAsync(ct);
        await transaction.CommitAsync(ct);
        long Count(BiddingRequestStatus status) => counts.GetValueOrDefault(status);
        return new(now, counts.Values.Sum(), Count(BiddingRequestStatus.Draft), Count(BiddingRequestStatus.Scheduled),
            Count(BiddingRequestStatus.Open), Count(BiddingRequestStatus.Closed), Count(BiddingRequestStatus.Cancelled),
            Count(BiddingRequestStatus.Awarded), Count(BiddingRequestStatus.Expired), bids.Values.Sum(),
            bids.GetValueOrDefault(SupplierBidStatus.Active), bids.GetValueOrDefault(SupplierBidStatus.Withdrawn), orders, totals);
    }

    private IQueryable<BiddingRequest> FilterDates(AdminBiddingDateRange query)
    {
        var requests = db.BiddingRequests.AsNoTracking();
        if (query.CreatedFromUtc is { } start)
            requests = requests.Where(request => request.CreatedAtUtc >= start);
        if (query.CreatedBeforeUtc is { } end)
            requests = requests.Where(request => request.CreatedAtUtc < end);
        return requests;
    }

    private IQueryable<StatusRow> StatusRows(AdminBiddingDateRange query, DateTimeOffset now) =>
        from request in FilterDates(query)
        join policy in db.ReverseBiddingSettingsVersions on request.SettingsVersionId equals (long?)policy.Id into versions
        from policy in versions.DefaultIfEmpty()
        select new StatusRow { Request = request, Status =
            request.Status == BiddingRequestStatus.Open || request.Status == BiddingRequestStatus.Scheduled ||
            request.Status == BiddingRequestStatus.Closed
                ? request.EndAtUtc <= now
                    ? policy != null && request.EndAtUtc <= now.AddMinutes(-policy.AwardWindowMinutes)
                        ? BiddingRequestStatus.Expired : BiddingRequestStatus.Closed
                    : request.Status == BiddingRequestStatus.Closed ? BiddingRequestStatus.Closed
                    : request.StartAtUtc > now ? BiddingRequestStatus.Scheduled : BiddingRequestStatus.Open
                : request.Status };

    private sealed class StatusRow
    {
        public required BiddingRequest Request { get; init; }
        public required BiddingRequestStatus Status { get; init; }
    }
}
