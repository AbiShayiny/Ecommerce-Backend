using System.Data;
using System.Runtime.CompilerServices;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class BiddingRequestRepository(ApplicationDbContext db, IProductRepository products) : IBiddingRequestRepository
{
    public Task<int?> FindBuyerIdAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Buyers.Where(buyer => buyer.ApplicationUserId == userId)
            .Select(buyer => (int?)buyer.Id).SingleOrDefaultAsync(cancellationToken);

    public Task<BiddingRequest?> FindAsync(int buyerId, long id, bool forUpdate, CancellationToken cancellationToken)
    {
        var requests = forUpdate
            ? WithRequestLock(id).Where(request => request.BuyerId == buyerId)
            : db.BiddingRequests.AsNoTracking().Where(request => request.BuyerId == buyerId && request.Id == id);
        return requests.Include(request => request.Items).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<BiddingRequest?> FindForUpdateAsync(long id, CancellationToken cancellationToken) =>
        WithRequestLock(id).Include(request => request.Items).SingleOrDefaultAsync(cancellationToken);

    public Task<BiddingLifecycleRow?> FindLifecycleAsync(int? buyerId, long id, CancellationToken cancellationToken) =>
        (from request in db.BiddingRequests.AsNoTracking()
         where request.Id == id && (buyerId == null || request.BuyerId == buyerId)
         join settings in db.ReverseBiddingSettingsVersions.AsNoTracking()
             on request.SettingsVersionId equals (long?)settings.Id into pinned
         from settings in pinned.DefaultIfEmpty()
         select new BiddingLifecycleRow(request, settings == null ? null : new BiddingLifecycleSettings(
             settings.Id, settings.MinimumDurationMinutes, settings.MaximumDurationMinutes, settings.DefaultDurationMinutes,
             settings.AllowScheduledBidding, settings.AllowExtensions, settings.MaximumExtensions,
             settings.MaximumExtensionMinutes, settings.AwardWindowMinutes, settings.EnableDeadlineReminders,
             settings.ReminderBeforeMinutes),
             new BiddingLifecycleQuotationCounts(
                 db.SupplierBids.Count(bid => bid.BiddingRequestId == request.Id && bid.Status == SupplierBidStatus.Active),
                 db.SupplierBids.Count(bid => bid.BiddingRequestId == request.Id && bid.Status == SupplierBidStatus.Withdrawn)),
             db.BiddingExtensions.Count(extension => extension.BiddingRequestId == request.Id),
             db.BiddingAwards.Where(award => award.BiddingRequestId == request.Id)
                 .Select(award => (DateTimeOffset?)award.AwardedAtUtc).SingleOrDefault()))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<BiddingTimelineHeader?> FindTimelineForUpdateAsync(int? buyerId, long id, CancellationToken cancellationToken) =>
        WithRequestLock(id).AsNoTracking().Where(request => buyerId == null || request.BuyerId == buyerId)
            .Select(request => new BiddingTimelineHeader(request,
                db.ReverseBiddingSettingsVersions.Where(settings => settings.Id == request.SettingsVersionId)
                    .Select(settings => (int?)settings.AwardWindowMinutes).SingleOrDefault()))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<int?> FindAwardWindowMinutesAsync(long settingsVersionId, CancellationToken cancellationToken) =>
        db.ReverseBiddingSettingsVersions.Where(settings => settings.Id == settingsVersionId)
            .Select(settings => (int?)settings.AwardWindowMinutes).SingleOrDefaultAsync(cancellationToken);

    public async Task<(IReadOnlyList<BiddingTimelineRow> Events, long TotalCount)> ListTimelineEventsAsync(
        long requestId, BiddingTimelineQuery query, DateTimeOffset now, DateTimeOffset? openedAt, DateTimeOffset? closedAt,
        CancellationToken cancellationToken)
    {
        // Project only event metadata. The parent lock protects both the count and the selected page.
        var events = db.Database.SqlQuery<BiddingTimelineRow>($"""
            SELECT EventType, OccurredAtUtc, SourceId, QuotationId, RevisionNumber, ExtensionNumber,
                PreviousEndAtUtc, NewEndAtUtc, ExtensionMinutes, Reason
            FROM (
                SELECT event.EventType, event.OccurredAtUtc, request.Id AS SourceId, CAST(NULL AS bigint) AS QuotationId,
                    CAST(NULL AS int) AS RevisionNumber, CAST(NULL AS int) AS ExtensionNumber,
                    CAST(NULL AS datetimeoffset) AS PreviousEndAtUtc, CAST(NULL AS datetimeoffset) AS NewEndAtUtc,
                    CAST(NULL AS int) AS ExtensionMinutes, event.Reason
                FROM dbo.BiddingRequests AS request
                CROSS APPLY (VALUES
                    ({(int)BiddingTimelineEventType.RequestCreated}, request.CreatedAtUtc, NULL),
                    ({(int)BiddingTimelineEventType.RequestPublished}, request.PublishedAtUtc, NULL),
                    ({(int)BiddingTimelineEventType.BiddingOpened}, CAST({openedAt} AS datetimeoffset), NULL),
                    ({(int)BiddingTimelineEventType.BiddingClosed}, CAST({closedAt} AS datetimeoffset), NULL),
                    ({(int)BiddingTimelineEventType.RequestCancelled}, request.CancelledAtUtc, request.CancellationReason),
                    ({(int)BiddingTimelineEventType.AwardWindowExpired}, request.ExpiredAtUtc, NULL)
                ) AS event (EventType, OccurredAtUtc, Reason)
                WHERE request.Id = {requestId}

                UNION ALL
                SELECT {(int)BiddingTimelineEventType.QuotationSubmitted}, bid.CreatedAtUtc, bid.Id, bid.Id,
                    NULL, NULL, NULL, NULL, NULL, NULL
                FROM dbo.SupplierBids AS bid WHERE bid.BiddingRequestId = {requestId}

                UNION ALL
                SELECT {(int)BiddingTimelineEventType.QuotationRevised}, revision.RevisedAtUtc, revision.Id, bid.Id,
                    revision.RevisionNumber, NULL, NULL, NULL, NULL, NULL
                FROM dbo.SupplierBids AS bid
                JOIN dbo.BidRevisions AS revision ON revision.SupplierBidId = bid.Id
                WHERE bid.BiddingRequestId = {requestId} AND revision.RevisionNumber > 1

                UNION ALL
                SELECT {(int)BiddingTimelineEventType.QuotationWithdrawn}, bid.WithdrawnAtUtc, bid.Id, bid.Id,
                    NULL, NULL, NULL, NULL, NULL, NULL
                FROM dbo.SupplierBids AS bid WHERE bid.BiddingRequestId = {requestId}

                UNION ALL
                SELECT {(int)BiddingTimelineEventType.DeadlineExtended}, extension.CreatedAtUtc, extension.Id, NULL,
                    NULL, extension.ExtensionNumber, extension.PreviousEndAtUtc, extension.NewEndAtUtc,
                    extension.ExtensionMinutes, extension.Reason
                FROM dbo.BiddingExtensions AS extension WHERE extension.BiddingRequestId = {requestId}

                UNION ALL
                SELECT {(int)BiddingTimelineEventType.AwardConfirmed}, award.AwardedAtUtc, award.BiddingRequestId,
                    NULL, NULL, NULL, NULL, NULL, NULL, NULL
                FROM dbo.BiddingAwards AS award WHERE award.BiddingRequestId = {requestId}
            ) AS timeline
            WHERE timeline.OccurredAtUtc <= {now}
            """);

        var total = await events.LongCountAsync(cancellationToken);
        var offset = ((long)query.Page - 1) * query.PageSize;
        if (offset >= total)
            return ([], total);

        var page = await events.OrderBy(row => row.OccurredAtUtc).ThenBy(row => row.EventType).ThenBy(row => row.SourceId)
            .Skip((int)offset).Take(query.PageSize).ToListAsync(cancellationToken);
        return (page, total);
    }

    public async Task<(BiddingLifecycleSettings? Settings, int Used)> ReadExtensionStateAsync(
        long requestId, long? settingsVersionId, CancellationToken cancellationToken)
    {
        var row = await db.ReverseBiddingSettingsVersions.AsNoTracking().Where(settings => settings.Id == settingsVersionId)
            .Select(settings => new
            {
                Policy = new BiddingLifecycleSettings(settings.Id, settings.MinimumDurationMinutes,
                    settings.MaximumDurationMinutes, settings.DefaultDurationMinutes, settings.AllowScheduledBidding,
                    settings.AllowExtensions, settings.MaximumExtensions, settings.MaximumExtensionMinutes,
                    settings.AwardWindowMinutes, settings.EnableDeadlineReminders, settings.ReminderBeforeMinutes),
                Used = db.BiddingExtensions.Count(extension => extension.BiddingRequestId == requestId)
            }).SingleOrDefaultAsync(cancellationToken);
        return row is null ? (null, 0) : (row.Policy, row.Used);
    }

    public void AddExtension(BiddingExtension extension) => db.BiddingExtensions.Add(extension);

    // Buyer cancellation and Supplier mutations acquire this same key before touching bids.
    private IQueryable<BiddingRequest> WithRequestLock(long id) => db.BiddingRequests.FromSqlInterpolated($"""
        SELECT * FROM [dbo].[BiddingRequests] WITH (UPDLOCK, HOLDLOCK, INDEX(PK_BiddingRequests))
        WHERE [Id] = {id}
        """);

    public Task<bool> HasActiveBidsAsync(long id, CancellationToken cancellationToken) =>
        db.SupplierBids.AnyAsync(bid => bid.BiddingRequestId == id && bid.Status == SupplierBidStatus.Active, cancellationToken);

    public async Task<(IReadOnlyList<ComparisonQuotationRow> Quotations, int TotalCount)> ListComparisonQuotationsAsync(
        long requestId, BiddingComparisonQuery query, CancellationToken cancellationToken)
    {
        var active = ActiveQuotations(requestId);
        var count = await active.CountAsync(cancellationToken);
        var offset = (int)(((long)query.Page - 1) * query.PageSize);
        if (offset >= count)
            return ([], count);

        var page = active.OrderBy(bid => bid.Id).Skip(offset).Take(query.PageSize);
        return (await ProjectQuotations(page, requestId).ToListAsync(cancellationToken), count);
    }

    public async IAsyncEnumerable<ComparisonQuotationRow> ReadComparisonQuotationsAsync(
        long requestId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        const int batchSize = 100;
        var active = ActiveQuotations(requestId);
        var lastId = 0L;
        while (true)
        {
            var page = active.Where(bid => bid.Id > lastId).OrderBy(bid => bid.Id).Take(batchSize);
            var batch = await ProjectQuotations(page, requestId).ToListAsync(cancellationToken);
            foreach (var quotation in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return quotation;
            }

            if (batch.Count < batchSize)
                yield break;

            lastId = batch[^1].Id;
        }
    }

    public async IAsyncEnumerable<AwardQuotationRow> ReadAwardQuotationsAsync(long requestId, int[] categoryIds,
        DateTimeOffset now, [EnumeratorCancellation] CancellationToken cancellationToken, long[]? bidIds = null)
    {
        const int batchSize = 100;
        var active = ActiveQuotations(requestId);
        if (bidIds is not null)
            active = active.Where(bid => bidIds.Contains(bid.Id));
        var eligibleSuppliers = products.MarketplaceSupplierIds(now);
        var catalogue = products.BiddingCatalogue(categoryIds);
        var lastId = 0L;
        while (true)
        {
            var page = active.Where(bid => bid.Id > lastId).OrderBy(bid => bid.Id).Take(batchSize);
            // The current committed revision is materialized in the bid header and line rows.
            var batch = await (from bid in page
                join supplier in db.Suppliers on bid.SupplierId equals supplier.Id
                orderby bid.Id
                select new AwardQuotationRow(bid.Id, bid.SupplierId, supplier.BusinessName,
                    eligibleSuppliers.Contains(bid.SupplierId), bid.CurrentRevisionNumber, bid.RowVersion, bid.TotalAmount,
                    (from item in bid.Items
                     join product in db.Set<ProductEntity>() on item.ProductId equals product.Id into offered
                     from product in offered.DefaultIfEmpty()
                     orderby item.BiddingRequestItemId, item.Id
                     select new AwardQuotationLineRow(item.Id, item.BiddingRequestItemId, item.ProductId,
                         item.Quantity, item.UnitPrice, item.LineTotal, item.WarrantyMonths, item.DeliveryDays,
                         (int?)product.SupplierId, product.Name, (int?)product.CategoryId, (int?)product.StockQuantity,
                         catalogue.Any(candidate => candidate.Id == item.ProductId))).ToList()))
                .AsSingleQuery().ToListAsync(cancellationToken);

            foreach (var quotation in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return quotation;
            }

            if (batch.Count < batchSize)
                yield break;

            lastId = batch[^1].Id;
        }
    }

    private IQueryable<SupplierBid> ActiveQuotations(long requestId) =>
        db.SupplierBids.AsNoTracking()
            .Where(bid => bid.BiddingRequestId == requestId && bid.Status == SupplierBidStatus.Active);

    private IQueryable<ComparisonQuotationRow> ProjectQuotations(IQueryable<SupplierBid> page, long requestId) =>
        (from bid in page
                                join supplier in db.Suppliers on bid.SupplierId equals supplier.Id
                                orderby bid.Id
                                select new ComparisonQuotationRow(bid.Id, bid.SupplierId, supplier.BusinessName,
                                    bid.CurrentRevisionNumber, bid.TotalAmount, bid.Terms, bid.CreatedAtUtc, bid.UpdatedAtUtc,
                                    (from item in bid.Items
                                     join product in db.Set<ProductEntity>() on item.ProductId equals product.Id
                                     where db.BiddingRequestItems.Any(requirement =>
                                         requirement.Id == item.BiddingRequestItemId &&
                                         requirement.BiddingRequestId == requestId)
                                     orderby item.BiddingRequestItemId
                                     select new BiddingComparisonOffer(item.BiddingRequestItemId, item.ProductId,
                                         product.Name, item.Quantity, item.UnitPrice, item.LineTotal, item.WarrantyMonths,
                                         item.DeliveryDays, item.Specifications, item.Terms)).ToList()))
            .AsSingleQuery();

    public async Task<BiddingRequestPage> ListAsync(int buyerId, BiddingRequestQuery query, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var summaries = db.BiddingRequests.AsNoTracking().Where(request => request.BuyerId == buyerId)
            .Select(request => new { Request = request, Status =
                request.Status == BiddingRequestStatus.Open || request.Status == BiddingRequestStatus.Scheduled
                    ? request.EndAtUtc <= now ? BiddingRequestStatus.Closed
                        : request.StartAtUtc > now ? BiddingRequestStatus.Scheduled : BiddingRequestStatus.Open
                    : request.Status });
        if (query.Status is { } status)
        {
            summaries = summaries.Where(request => request.Status == status);
        }

        var total = await summaries.CountAsync(cancellationToken);
        var offset = (int)(((long)query.Page - 1) * query.PageSize);
        var items = await summaries.OrderByDescending(row => row.Request.CreatedAtUtc)
            .ThenByDescending(row => row.Request.Id).Skip(offset).Take(query.PageSize)
            .Select(row => new BiddingRequestSummary(row.Request.Id, row.Request.Title, row.Status,
                row.Request.Items.Count, row.Request.CreatedAtUtc, row.Request.UpdatedAtUtc,
                row.Request.StartAtUtc, row.Request.EndAtUtc)).ToListAsync(cancellationToken);
        return new BiddingRequestPage(items, query.Page, query.PageSize, total);
    }

    public Task<IDbContextTransaction> BeginWriteAsync(CancellationToken cancellationToken) =>
        db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

    public void Add(BiddingRequest request) => db.BiddingRequests.Add(request);
    public void Remove(BiddingRequest request) => db.BiddingRequests.Remove(request);
    public void MarkDraftEdited(BiddingRequest request) => db.Entry(request).Property(value => value.UpdatedAtUtc).IsModified = true;
    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
