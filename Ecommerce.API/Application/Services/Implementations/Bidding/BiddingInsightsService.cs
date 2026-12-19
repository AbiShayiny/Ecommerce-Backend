using System.Globalization;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Services.Implementations;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public enum InsightOutcome
{
    Success,
    BuyerIneligible,
    NotFound,
    OffersSealed,
    Invalid
}

public sealed record InsightResult<T>(InsightOutcome Outcome, T? Value = default, string? Error = null)
{
    public static InsightResult<T> Ok(T value) => new(InsightOutcome.Success, value);
}

/// <summary>
/// Read-only Buyer and Admin views over reverse-bidding requests. All values are derived from
/// the existing request, offer, award, extension and order records; no state is changed.
/// Offer contents stay sealed for Buyers until the request closes.
/// </summary>
public sealed class BiddingInsightsService(ApplicationDbContext db, OrderReadService orders, TimeProvider clock)
{
    private const string ExpiredStatus = "Expired";

    // ------------------------------------------------------------------ Buyer

    public Task<InsightResult<BuyerBiddingLifecycleResponse>> LifecycleAsync(Guid userId, long id, CancellationToken ct) =>
        ForBuyer(userId, id, ct, snapshot => InsightResult<BuyerBiddingLifecycleResponse>.Ok(new(
            Id(id), snapshot.EffectiveStatus, snapshot.Now,
            new BiddingTimestampsResponse(snapshot.Request.CreatedAtUtc, snapshot.Request.StartAtUtc,
                snapshot.Request.EndAtUtc, snapshot.AwardDeadline),
            snapshot.Request.SettingsVersionId is { } settingsId ? new BiddingPinnedSettings(Id(settingsId)) : null,
            new BiddingQuotationCounts(snapshot.ActiveOffers.Count, snapshot.WithdrawnOffers.Count))));

    public Task<InsightResult<BiddingTimelineResponse>> BuyerTimelineAsync(
        Guid userId, long id, int page, int pageSize, CancellationToken ct) =>
        ForBuyer(userId, id, ct, snapshot => InsightResult<BiddingTimelineResponse>.Ok(
            Timeline(snapshot, page, pageSize, includeOfferEvents: snapshot.OffersVisible)));

    public Task<InsightResult<BuyerBiddingRankingResponse>> RankingAsync(Guid userId, long id,
        decimal priceWeight, decimal warrantyWeight, decimal deliveryWeight, int resultLimit, CancellationToken ct)
    {
        decimal[] weights = [priceWeight, warrantyWeight, deliveryWeight];
        if (weights.Any(w => w < 0 || w > 100) || weights.All(w => w == 0) || resultLimit is < 1 or > 50)
            return Task.FromResult(new InsightResult<BuyerBiddingRankingResponse>(InsightOutcome.Invalid,
                Error: "Weights must be between 0 and 100 (not all zero) and resultLimit between 1 and 50."));

        return ForBuyer(userId, id, ct, snapshot =>
        {
            if (!snapshot.OffersVisible) return Sealed<BuyerBiddingRankingResponse>();
            var offers = snapshot.EligibleOffers();
            var itemRankings = snapshot.Request.Items.OrderBy(i => i.DisplayOrder).ThenBy(i => i.Id).Select(item =>
            {
                var lines = offers
                    .SelectMany(o => o.Items.Where(l => l.BiddingRequestItemId == item.Id && l.Quantity == item.Quantity)
                        .Select(l => (Offer: o, Line: l)))
                    .ToList();
                var best = lines.Count == 0 ? 0 : lines.Min(x => x.Line.LineTotal);
                var ranked = lines.OrderBy(x => x.Line.LineTotal).ThenBy(x => x.Offer.CreatedAtUtc)
                    .Select((x, index) => new RankedOffer(Id(x.Offer.Id), snapshot.SupplierName(x.Offer.SupplierId),
                        index + 1, Score(best, x.Line.LineTotal, weights), x.Line.LineTotal))
                    .Take(resultLimit).ToList();
                return new ItemRanking(Id(item.Id), item.ProductName, lines.Count, ranked);
            }).ToList();

            var complete = offers.Where(snapshot.CoversCompleteBasket).ToList();
            var bestTotal = complete.Count == 0 ? 0 : complete.Min(o => o.TotalAmount);
            var basket = complete.OrderBy(o => o.TotalAmount).ThenBy(o => o.CreatedAtUtc)
                .Select((o, index) => new RankedOffer(Id(o.Id), snapshot.SupplierName(o.SupplierId), index + 1,
                    Score(bestTotal, o.TotalAmount, weights), o.TotalAmount))
                .Take(resultLimit).ToList();

            return InsightResult<BuyerBiddingRankingResponse>.Ok(new(Id(id),
                "Weighted score (0-100). Price is scored relative to the lowest eligible quote; offers do not record " +
                "warranty or delivery terms, so those weights are applied as a neutral score for every offer.",
                snapshot.ActiveOffers.Count, resultLimit, itemRankings, basket));
        });
    }

    public Task<InsightResult<BuyerGeneratedOrdersResponse>> GeneratedOrdersAsync(Guid userId, long id, CancellationToken ct) =>
        ForBuyerAsync(userId, id, ct, async snapshot =>
        {
            if (snapshot.Award is null) return new InsightResult<BuyerGeneratedOrdersResponse>(InsightOutcome.NotFound);
            var details = new List<OrderDetailsResponse>();
            foreach (var orderId in snapshot.OrderBySupplier.Values.Distinct().OrderBy(x => x))
            {
                if (await orders.FindOwnedAsync(orderId, userId, ct) is { } detail) details.Add(detail);
            }
            return InsightResult<BuyerGeneratedOrdersResponse>.Ok(new(Id(snapshot.Award.Id), Id(id), details));
        });

    public Task<InsightResult<BuyerAwardEligibilityResponse>> AwardEligibilityAsync(
        Guid userId, long id, int page, int pageSize, CancellationToken ct) =>
        ForBuyer(userId, id, ct, snapshot =>
        {
            if (!snapshot.OffersVisible) return Sealed<BuyerAwardEligibilityResponse>();
            (page, pageSize) = Paging(page, pageSize);
            var currency = snapshot.PrimaryCurrency;
            var requested = snapshot.Request.Items.ToDictionary(i => i.Id);
            var quotations = snapshot.ActiveOffers.OrderBy(o => o.TotalAmount).ThenBy(o => o.Id).Select(offer =>
            {
                var offerReasons = new List<string>();
                if (offer.Currency != currency) offerReasons.Add("CurrencyMismatch");
                var items = offer.Items.OrderBy(l => l.BiddingRequestItemId).Select(line =>
                {
                    var reasons = new List<string>(offerReasons);
                    requested.TryGetValue(line.BiddingRequestItemId, out var item);
                    if (item is null) reasons.Add("UnknownRequestItem");
                    else if (line.Quantity != item.Quantity) reasons.Add("QuantityMismatch");
                    return new EligibilityItem(Id(line.BiddingRequestItemId), Id(line.Id), item?.ProductName,
                        line.Quantity, line.UnitPrice, line.LineTotal, reasons.Count == 0, reasons);
                }).ToList();
                var completeEligible = items.Count(i => i.IsEligible) == requested.Count;
                if (!completeEligible) offerReasons.Add("IncompleteBasket");
                return new EligibilityQuotation(Id(offer.Id), snapshot.SupplierName(offer.SupplierId), 1,
                    offer.TotalAmount, completeEligible, offerReasons, items);
            }).ToList();

            var eligibleItemIds = quotations.SelectMany(q => q.Items).Where(i => i.IsEligible)
                .Select(i => i.BiddingRequestItemId).ToHashSet();
            var missing = requested.Keys.OrderBy(x => x).Select(Id).Where(x => !eligibleItemIds.Contains(x)).ToList();
            var windowOpen = snapshot.EffectiveStatus == nameof(BiddingRequestStatus.Closed) && snapshot.Award is null;
            var information = snapshot.Award is not null ? "This request has already been awarded."
                : windowOpen ? $"Awards can be submitted until {snapshot.AwardDeadline:u}."
                : "The award window is not open.";

            return InsightResult<BuyerAwardEligibilityResponse>.Ok(new(Id(id), snapshot.EffectiveStatus, snapshot.Now,
                snapshot.AwardDeadline, snapshot.ActiveOffers.Count,
                quotations.Count(q => q.Items.Any(i => i.IsEligible)),
                quotations.Count(q => q.IsCompleteBasketEligible), missing, page, pageSize,
                quotations.Skip((page - 1) * pageSize).Take(pageSize).ToList(), information));
        });

    public Task<InsightResult<BuyerSplitBasketResponse>> SplitBasketAsync(Guid userId, long id,
        decimal priceWeight, decimal warrantyWeight, decimal deliveryWeight, CancellationToken ct)
    {
        decimal[] weights = [priceWeight, warrantyWeight, deliveryWeight];
        if (weights.Any(w => w < 0 || w > 100) || weights.All(w => w == 0))
            return Task.FromResult(new InsightResult<BuyerSplitBasketResponse>(InsightOutcome.Invalid,
                Error: "Weights must be between 0 and 100 and not all zero."));

        return ForBuyer(userId, id, ct, snapshot =>
        {
            if (!snapshot.OffersVisible) return Sealed<BuyerSplitBasketResponse>();
            var offers = snapshot.EligibleOffers();
            var items = snapshot.Request.Items.OrderBy(i => i.DisplayOrder).ThenBy(i => i.Id).ToList();

            var cheapest = new List<SplitAllocation>();
            var missing = new List<string>();
            foreach (var item in items)
            {
                var best = offers.SelectMany(o => o.Items
                        .Where(l => l.BiddingRequestItemId == item.Id && l.Quantity == item.Quantity)
                        .Select(l => (Offer: o, Line: l)))
                    .OrderBy(x => x.Line.LineTotal).ThenBy(x => x.Offer.CreatedAtUtc)
                    .FirstOrDefault();
                if (best.Line is null) { missing.Add(Id(item.Id)); continue; }
                cheapest.Add(Allocation(snapshot, item, best.Offer, best.Line));
            }

            SplitOption? lowest = missing.Count == 0 ? Option("LowestCost", cheapest) : null;
            SplitOption? single = offers.Where(snapshot.CoversCompleteBasket)
                .OrderBy(o => o.TotalAmount).ThenBy(o => o.CreatedAtUtc)
                .Select(o => Option("SingleSupplier", items.Select(item => Allocation(snapshot, item, o,
                    o.Items.First(l => l.BiddingRequestItemId == item.Id))).ToList()))
                .FirstOrDefault();
            SplitOption? multi = lowest is not null && cheapest.Select(a => a.SupplierBidId).Distinct().Count() > 1
                ? lowest with { RecommendationType = "MultiSupplier" } : null;
            SplitOption? bestValue = lowest is null ? null : lowest with { RecommendationType = "BestValue" };

            var limitations = new List<string>
            {
                "Offers do not record warranty or delivery terms, so best value is equal to lowest cost.",
                "Only submitted offers in the request's primary currency with the full requested quantity are considered."
            };
            var explanation = missing.Count == 0
                ? "Each requested item is assigned to the lowest eligible quote; a single-supplier option is shown when one offer covers the whole basket."
                : "Some requested items have no eligible quote, so a complete split basket cannot be formed.";

            return InsightResult<BuyerSplitBasketResponse>.Ok(new(Id(id), explanation, limitations, missing,
                lowest, bestValue, single, multi));
        });
    }

    public Task<InsightResult<BuyerOfferComparisonV2Response>> ComparisonAsync(
        Guid userId, long id, int page, int pageSize, CancellationToken ct) =>
        ForBuyer(userId, id, ct, snapshot =>
        {
            if (!snapshot.OffersVisible) return Sealed<BuyerOfferComparisonV2Response>();
            (page, pageSize) = Paging(page, pageSize);
            var names = snapshot.Request.Items.ToDictionary(i => i.Id, i => i.ProductName);
            var quotations = snapshot.ActiveOffers.OrderBy(o => o.TotalAmount).ThenBy(o => o.Id)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(o => new ComparisonQuotation(Id(o.Id), snapshot.SupplierName(o.SupplierId), 1, o.TotalAmount,
                    o.Items.Count, snapshot.CoversCompleteBasket(o),
                    o.Items.OrderBy(l => l.BiddingRequestItemId).Select(l => new ComparisonQuotationItem(
                        Id(l.BiddingRequestItemId), names.GetValueOrDefault(l.BiddingRequestItemId, ""), l.Quantity,
                        l.UnitPrice, l.LineTotal)).ToList()))
                .ToList();
            return InsightResult<BuyerOfferComparisonV2Response>.Ok(new(
                new ComparisonRequestHeader(Id(id), snapshot.Request.Title, snapshot.EffectiveStatus,
                    snapshot.Request.Items.Count, snapshot.ActiveOffers.Count),
                snapshot.Request.Items.OrderBy(i => i.DisplayOrder).ThenBy(i => i.Id)
                    .Select(i => new ComparisonRequestItem(Id(i.Id), i.ProductName, i.Quantity)).ToList(),
                quotations, page, pageSize));
        });

    public Task<InsightResult<BuyerBiddingAwardV2Response>> AwardAsync(Guid userId, long id, CancellationToken ct) =>
        ForBuyer(userId, id, ct, snapshot =>
        {
            if (snapshot.Award is not { } award) return new InsightResult<BuyerBiddingAwardV2Response>(InsightOutcome.NotFound);
            var requested = snapshot.Request.Items.ToDictionary(i => i.Id);
            var suppliers = award.Items.GroupBy(i => i.SupplierId).OrderBy(g => g.Key).Select(group => new AwardSupplier(
                group.Key, snapshot.SupplierName(group.Key),
                snapshot.OrderBySupplier.TryGetValue(group.Key, out var orderId) ? orderId.ToString("D") : "",
                group.Sum(i => i.LineTotal),
                group.OrderBy(i => i.BiddingRequestItemId).Select(i => new AwardSupplierItem(
                    Id(i.BiddingRequestItemId), Id(i.BiddingOfferId), snapshot.OfferLineId(i.BiddingOfferId, i.BiddingRequestItemId),
                    requested.TryGetValue(i.BiddingRequestItemId, out var item) ? item.ReferenceProductId ?? 0 : 0,
                    item?.ProductName ?? "", i.Quantity, i.UnitPrice, i.LineTotal)).ToList())).ToList();
            return InsightResult<BuyerBiddingAwardV2Response>.Ok(new(Id(award.Id), Id(id), award.AwardedAtUtc,
                award.Currency, award.TotalAmount, suppliers));
        });

    // ------------------------------------------------------------------ Admin

    public async Task<AdminBiddingRequestPage> AdminListAsync(
        int page, int pageSize, string? search, string? status, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize);
        var now = Now();
        var query = db.Set<BiddingRequest>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = long.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out var requestId)
                ? query.Where(r => r.Id == requestId || r.Title.Contains(term))
                : query.Where(r => r.Title.Contains(term));
        }

        var rows = await RequestRows(query).OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id).ToListAsync(ct);
        IEnumerable<RequestRow> filtered = rows;
        if (!string.IsNullOrWhiteSpace(status))
            filtered = rows.Where(r => string.Equals(r.EffectiveStatus(now), status.Trim(), StringComparison.OrdinalIgnoreCase));
        var list = filtered.ToList();

        var pageRows = list.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var ids = pageRows.Select(r => r.Id).ToArray();
        var counts = await OfferCounts(ids, ct);
        var buyerIds = pageRows.Select(r => r.BuyerId).Distinct().ToArray();
        var buyers = await db.Buyers.AsNoTracking().Where(b => buyerIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.FullName, ct);

        return new AdminBiddingRequestPage(now, page, pageSize, list.Count, pageRows.Select(r =>
        {
            counts.TryGetValue(r.Id, out var c);
            return new AdminBiddingRequestSummary(Id(r.Id), r.BuyerId, buyers.GetValueOrDefault(r.BuyerId), r.Title,
                r.EffectiveStatus(now), r.CreatedAtUtc, r.PublishedAtUtc, r.StartAtUtc, r.EndAtUtc, c.Active, c.Withdrawn,
                r.AwardId is { } awardId ? Id(awardId) : null);
        }).ToList());
    }

    public async Task<AdminBiddingDashboardResponse> AdminDashboardAsync(CancellationToken ct)
    {
        var now = Now();
        var rows = await RequestRows(db.Set<BiddingRequest>().AsNoTracking()).ToListAsync(ct);
        var statuses = rows.Select(r => r.EffectiveStatus(now)).ToList();
        int Count(string s) => statuses.Count(x => x == s);
        var offerStatuses = await db.Set<BiddingOffer>().AsNoTracking()
            .GroupBy(o => o.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var active = offerStatuses.Where(x => x.Key == BiddingOfferStatus.Submitted).Sum(x => x.Count);
        var withdrawn = offerStatuses.Where(x => x.Key == BiddingOfferStatus.Withdrawn).Sum(x => x.Count);
        var generatedOrders = await db.Orders.AsNoTracking().CountAsync(o => o.BiddingAwardId != null, ct);
        var totals = await db.Set<BiddingAward>().AsNoTracking().GroupBy(a => a.Currency)
            .Select(g => new CurrencyTotal(g.Key, g.Sum(a => a.TotalAmount))).ToListAsync(ct);

        return new AdminBiddingDashboardResponse(now, rows.Count,
            Count(nameof(BiddingRequestStatus.Draft)), Count(nameof(BiddingRequestStatus.Scheduled)),
            Count(nameof(BiddingRequestStatus.Open)), Count(nameof(BiddingRequestStatus.Closed)),
            Count(nameof(BiddingRequestStatus.Cancelled)), Count(nameof(BiddingRequestStatus.Awarded)),
            Count(ExpiredStatus), active + withdrawn, active, withdrawn, generatedOrders,
            totals.OrderBy(t => t.Currency).ToList());
    }

    public async Task<AdminBiddingDetailsResponse?> AdminDetailsAsync(long id, CancellationToken ct)
    {
        var snapshot = await LoadAsync(id, buyerId: null, ct);
        if (snapshot is null) return null;
        var request = snapshot.Request;
        var buyerName = await db.Buyers.AsNoTracking().Where(b => b.Id == request.BuyerId)
            .Select(b => b.FullName).SingleOrDefaultAsync(ct);
        var settings = snapshot.Settings;
        var isLive = snapshot.EffectiveStatus is nameof(BiddingRequestStatus.Scheduled) or nameof(BiddingRequestStatus.Open);
        int? remaining = settings is null ? null : Math.Max(0, settings.MaximumExtensions - request.ExtensionCount);
        string? extensionUnavailable = settings is null ? "The request has not been published."
            : !settings.AllowExtensions ? "Extensions are disabled by the pinned settings."
            : !isLive ? "Only scheduled or open requests can be extended."
            : remaining == 0 ? "The maximum number of extensions has been used." : null;
        var awardWindowOpen = snapshot.EffectiveStatus == nameof(BiddingRequestStatus.Closed) && snapshot.Award is null;
        var expiredAt = snapshot.EffectiveStatus == ExpiredStatus ? snapshot.AwardDeadline : null;

        var lifecycle = new AdminLifecycle(Id(id), snapshot.EffectiveStatus, Convert.ToBase64String(request.RowVersion),
            new AdminLifecycleTimestamps(request.CreatedAtUtc, request.PublishedAtUtc, request.RequestedStartAtUtc,
                request.StartAtUtc, request.EndAtUtc, request.CancelledAtUtc, snapshot.AwardDeadline,
                snapshot.Award?.AwardedAtUtc, expiredAt),
            new AdminQuotationTotals(snapshot.ActiveOffers.Count, snapshot.WithdrawnOffers.Count, snapshot.Offers.Count),
            new AdminFutureActions(extensionUnavailable is null, awardWindowOpen,
                "Admins can view bidding activity; only the owning Buyer can extend or award a request."),
            new AdminExtensionPolicy(request.ExtensionCount, remaining, settings?.MaximumExtensions,
                settings?.MaximumExtensionMinutes, extensionUnavailable));

        var award = snapshot.Award is not { } a ? null : new AdminAward(Id(a.Id), Id(id), a.AwardedAtUtc, a.Currency,
            a.TotalAmount, a.Items.GroupBy(i => i.SupplierId).OrderBy(g => g.Key).Select(g => new AdminAwardSupplier(
                g.Key, snapshot.OrderBySupplier.TryGetValue(g.Key, out var orderId) ? orderId.ToString("D") : "",
                g.OrderBy(i => i.BiddingRequestItemId).Select(i => new AdminAwardItem(Id(i.BiddingRequestItemId),
                    Id(i.BiddingOfferId), snapshot.OfferLineId(i.BiddingOfferId, i.BiddingRequestItemId))).ToList())).ToList());

        return new AdminBiddingDetailsResponse(request.BuyerId, buyerName, request.Title, request.DeliveryLocation,
            request.TargetBudget, request.CancellationReason,
            request.Items.OrderBy(i => i.DisplayOrder).ThenBy(i => i.Id).Select(i => new AdminRequestedItem(Id(i.Id),
                i.ProductName, i.CategoryId, i.Quantity, i.Specifications, i.TargetBudget)).ToList(),
            lifecycle,
            snapshot.Extensions.Select(e => new AdminExtensionRecord(e.ExtensionNumber, e.PreviousEndAtUtc, e.NewEndAtUtc,
                e.ExtensionMinutes, "", e.CreatedAtUtc)).ToList(),
            snapshot.Offers.OrderBy(o => o.CreatedAtUtc).Select(o => new AdminQuotation(Id(o.Id), o.SupplierId,
                snapshot.SupplierName(o.SupplierId), o.Status.ToString(), 1, o.TotalAmount, o.CreatedAtUtc,
                o.Status == BiddingOfferStatus.Withdrawn ? o.UpdatedAtUtc : null)).ToList(),
            award);
    }

    public async Task<BiddingTimelineResponse?> AdminTimelineAsync(long id, int page, int pageSize, CancellationToken ct)
    {
        var snapshot = await LoadAsync(id, buyerId: null, ct);
        return snapshot is null ? null : Timeline(snapshot, page, pageSize, includeOfferEvents: true);
    }

    // ------------------------------------------------------------------ Shared

    private async Task<InsightResult<T>> ForBuyer<T>(Guid userId, long id, CancellationToken ct,
        Func<Snapshot, InsightResult<T>> build) => await ForBuyerAsync(userId, id, ct, s => Task.FromResult(build(s)));

    private async Task<InsightResult<T>> ForBuyerAsync<T>(Guid userId, long id, CancellationToken ct,
        Func<Snapshot, Task<InsightResult<T>>> build)
    {
        var buyerId = await db.Buyers.AsNoTracking()
            .Where(b => b.ApplicationUserId == userId && b.ApplicationUser.IsActive)
            .Select(b => (int?)b.Id).SingleOrDefaultAsync(ct);
        if (buyerId is null) return new(InsightOutcome.BuyerIneligible);
        var snapshot = await LoadAsync(id, buyerId, ct);
        return snapshot is null ? new(InsightOutcome.NotFound) : await build(snapshot);
    }

    private static InsightResult<T> Sealed<T>() => new(InsightOutcome.OffersSealed,
        Error: "Offers are sealed until the bidding request closes.");

    private async Task<Snapshot?> LoadAsync(long id, int? buyerId, CancellationToken ct)
    {
        if (id <= 0) return null;
        var request = await db.Set<BiddingRequest>().AsNoTracking().Include(r => r.Items)
            .Where(r => r.Id == id && (buyerId == null || r.BuyerId == buyerId))
            .AsSplitQuery().SingleOrDefaultAsync(ct);
        if (request is null) return null;

        var offers = await db.Set<BiddingOffer>().AsNoTracking().Include(o => o.Items)
            .Where(o => o.BiddingRequestId == id).AsSplitQuery().ToListAsync(ct);
        var award = await db.Set<BiddingAward>().AsNoTracking().Include(a => a.Items)
            .SingleOrDefaultAsync(a => a.BiddingRequestId == id, ct);
        var orderBySupplier = award is null ? new Dictionary<int, Guid>()
            : await db.Orders.AsNoTracking().Where(o => o.BiddingAwardId == award.Id)
                .ToDictionaryAsync(o => o.SupplierId, o => o.Id, ct);
        var settings = request.SettingsVersionId is { } settingsId
            ? await db.Set<ReverseBiddingSettingsVersion>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == settingsId, ct)
            : null;
        var extensions = await db.Set<BiddingRequestExtension>().AsNoTracking()
            .Where(e => e.BiddingRequestId == id).OrderBy(e => e.ExtensionNumber).ToListAsync(ct);
        var supplierIds = offers.Select(o => o.SupplierId)
            .Concat(award?.Items.Select(i => i.SupplierId) ?? []).Distinct().ToArray();
        var supplierNames = await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.BusinessName, ct);

        return new Snapshot(request, offers, award, orderBySupplier, settings, extensions, supplierNames, Now());
    }

    private BiddingTimelineResponse Timeline(Snapshot s, int page, int pageSize, bool includeOfferEvents)
    {
        (page, pageSize) = Paging(page, pageSize);
        var r = s.Request;
        var events = new List<BiddingTimelineEvent>
        {
            Event("Created", r.CreatedAtUtc, "Buyer", "Request created", "The Buyer created the bidding request draft.")
        };
        if (r.PublishedAtUtc is { } published)
            events.Add(Event("Published", published, "Buyer", "Request published",
                $"Bidding window {r.StartAtUtc:u} to {r.EndAtUtc:u}."));
        if (r.StartAtUtc is { } start && start <= s.Now && r.PublishedAtUtc is not null && start > r.PublishedAtUtc)
            events.Add(Event("Opened", start, "System", "Bidding opened", "Suppliers could start submitting offers."));
        foreach (var e in s.Extensions)
            events.Add(Event("Extended", e.CreatedAtUtc, "Buyer", $"Deadline extended (#{e.ExtensionNumber})",
                $"Deadline moved by {e.ExtensionMinutes} minutes.") with
            {
                ExtensionNumber = e.ExtensionNumber, PreviousEndAtUtc = e.PreviousEndAtUtc,
                NewEndAtUtc = e.NewEndAtUtc, ExtensionMinutes = e.ExtensionMinutes
            });
        if (includeOfferEvents)
        {
            foreach (var o in s.Offers)
            {
                events.Add(Event("QuotationSubmitted", o.CreatedAtUtc, "Supplier", "Quotation submitted",
                    $"{s.SupplierName(o.SupplierId)} submitted a quotation.") with { QuotationId = Id(o.Id), RevisionNumber = 1 });
                if (o.Status == BiddingOfferStatus.Withdrawn)
                    events.Add(Event("QuotationWithdrawn", o.UpdatedAtUtc, "Supplier", "Quotation withdrawn",
                        $"{s.SupplierName(o.SupplierId)} withdrew a quotation.") with { QuotationId = Id(o.Id) });
            }
        }
        if (r.CancelledAtUtc is { } cancelled)
            events.Add(Event("Cancelled", cancelled, "Buyer", "Request cancelled", r.CancellationReason ?? "")
                with { Reason = r.CancellationReason });
        if (r.EndAtUtc is { } end && end <= s.Now && r.CancelledAtUtc is null && r.PublishedAtUtc is not null)
            events.Add(Event("Closed", end, "System", "Bidding closed", "The submission deadline passed."));
        if (s.Award is { } award)
            events.Add(Event("Awarded", award.AwardedAtUtc, "Buyer", "Request awarded",
                $"Award total {award.TotalAmount:0.00} {award.Currency}.") with
            {
                GeneratedOrderIds = s.OrderBySupplier.Values.Select(x => x.ToString("D")).OrderBy(x => x).ToList()
            });
        else if (s.EffectiveStatus == ExpiredStatus && s.AwardDeadline is { } deadline)
            events.Add(Event("Expired", deadline, "System", "Award window expired", "No award was made in time."));

        var ordered = events.OrderBy(e => e.OccurredAtUtc).ToList();
        var milestones = new List<BiddingMilestone>();
        if (s.EffectiveStatus is nameof(BiddingRequestStatus.Scheduled) && r.StartAtUtc is { } nextStart)
            milestones.Add(new("BiddingOpens", nextStart));
        if (s.EffectiveStatus is nameof(BiddingRequestStatus.Scheduled) or nameof(BiddingRequestStatus.Open) &&
            r.EndAtUtc is { } nextEnd)
            milestones.Add(new("BiddingCloses", nextEnd));
        if (s.Award is null && s.AwardDeadline is { } awardDeadline && awardDeadline > s.Now &&
            s.EffectiveStatus is not (nameof(BiddingRequestStatus.Cancelled) or nameof(BiddingRequestStatus.Draft)))
            milestones.Add(new("AwardDeadline", awardDeadline));

        var info = s.AwardDeadline is { } d ? $"The award window ends at {d:u}." : "The award deadline is set when the request is published.";
        return new BiddingTimelineResponse(Id(r.Id), s.EffectiveStatus, s.Now,
            ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(), milestones, page, pageSize, ordered.Count, info);
    }

    private static BiddingTimelineEvent Event(string type, DateTimeOffset at, string source, string title, string description) =>
        new(type, at, source, title, description, source == "System" ? null : source,
            null, null, null, null, null, null, null, null);

    private IQueryable<RequestRow> RequestRows(IQueryable<BiddingRequest> requests) =>
        from r in requests
        select new RequestRow(r.Id, r.BuyerId, r.Title, r.Status, r.CreatedAtUtc, r.PublishedAtUtc, r.StartAtUtc, r.EndAtUtc,
            db.Set<ReverseBiddingSettingsVersion>().Where(s => s.Id == r.SettingsVersionId)
                .Select(s => (int?)s.AwardWindowMinutes).FirstOrDefault(),
            db.Set<BiddingAward>().Where(a => a.BiddingRequestId == r.Id).Select(a => (long?)a.Id).FirstOrDefault());

    private async Task<Dictionary<long, (int Active, int Withdrawn)>> OfferCounts(long[] ids, CancellationToken ct)
    {
        var rows = await db.Set<BiddingOffer>().AsNoTracking().Where(o => ids.Contains(o.BiddingRequestId))
            .GroupBy(o => new { o.BiddingRequestId, o.Status })
            .Select(g => new { g.Key.BiddingRequestId, g.Key.Status, Count = g.Count() }).ToListAsync(ct);
        return rows.GroupBy(x => x.BiddingRequestId).ToDictionary(g => g.Key, g => (
            g.Where(x => x.Status == BiddingOfferStatus.Submitted).Sum(x => x.Count),
            g.Where(x => x.Status == BiddingOfferStatus.Withdrawn).Sum(x => x.Count)));
    }

    private static decimal Score(decimal best, decimal value, decimal[] weights)
    {
        var priceScore = value <= 0 ? 0 : 100m * best / value;
        const decimal neutral = 50m;
        var total = weights.Sum();
        return decimal.Round((weights[0] * priceScore + weights[1] * neutral + weights[2] * neutral) / total, 2);
    }

    private static SplitAllocation Allocation(Snapshot s, BiddingRequestItem item, BiddingOffer offer, BiddingOfferItem line) =>
        new(Id(item.Id), Id(offer.Id), Id(line.Id), s.SupplierName(offer.SupplierId), item.ProductName, line.Quantity, line.LineTotal);

    private static SplitOption Option(string type, List<SplitAllocation> allocations) =>
        new(type, "Optimal", true, allocations.Sum(a => a.NegotiatedLineTotal), allocations);

    private static (int Page, int PageSize) Paging(int page, int pageSize) =>
        (Math.Max(1, page), pageSize is < 1 or > 100 ? 25 : pageSize);

    private DateTimeOffset Now() => clock.GetUtcNow().ToUniversalTime();

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed record RequestRow(long Id, int BuyerId, string Title, BiddingRequestStatus Status,
        DateTimeOffset CreatedAtUtc, DateTimeOffset? PublishedAtUtc, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
        int? AwardWindowMinutes, long? AwardId)
    {
        public string EffectiveStatus(DateTimeOffset now) =>
            Effective(Status, StartAtUtc, EndAtUtc, AwardWindowMinutes, AwardId is not null, now);
    }

    internal static string Effective(BiddingRequestStatus status, DateTimeOffset? start, DateTimeOffset? end,
        int? awardWindowMinutes, bool hasAward, DateTimeOffset now)
    {
        var effective = BiddingRequest.EffectiveStatusAt(status, start, end, now);
        if (hasAward) return nameof(BiddingRequestStatus.Awarded);
        if (effective == BiddingRequestStatus.Closed && end is { } e && awardWindowMinutes is { } window &&
            now >= e.AddMinutes(window))
            return ExpiredStatus;
        return effective.ToString();
    }

    private sealed record Snapshot(
        BiddingRequest Request, List<BiddingOffer> Offers, BiddingAward? Award, Dictionary<int, Guid> OrderBySupplier,
        ReverseBiddingSettingsVersion? Settings, List<BiddingRequestExtension> Extensions,
        Dictionary<int, string> SupplierNames, DateTimeOffset Now)
    {
        public List<BiddingOffer> ActiveOffers { get; } = Offers.Where(o => o.Status == BiddingOfferStatus.Submitted).ToList();
        public List<BiddingOffer> WithdrawnOffers { get; } = Offers.Where(o => o.Status == BiddingOfferStatus.Withdrawn).ToList();

        public DateTimeOffset? AwardDeadline =>
            Request.EndAtUtc is { } end && Settings is { } s ? end.AddMinutes(s.AwardWindowMinutes) : null;

        public string EffectiveStatus => Effective(Request.Status, Request.StartAtUtc, Request.EndAtUtc,
            Settings?.AwardWindowMinutes, Award is not null, Now);

        public bool OffersVisible => EffectiveStatus is nameof(BiddingRequestStatus.Closed) or
            nameof(BiddingRequestStatus.Awarded) or ExpiredStatus;

        public string PrimaryCurrency => ActiveOffers.GroupBy(o => o.Currency)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key).FirstOrDefault() ?? "";

        public List<BiddingOffer> EligibleOffers()
        {
            var currency = PrimaryCurrency;
            return ActiveOffers.Where(o => o.Currency == currency).ToList();
        }

        public bool CoversCompleteBasket(BiddingOffer offer) => Request.Items.All(item =>
            offer.Items.Any(l => l.BiddingRequestItemId == item.Id && l.Quantity == item.Quantity));

        public string SupplierName(int supplierId) => SupplierNames.GetValueOrDefault(supplierId, $"Supplier {supplierId}");

        public string OfferLineId(long offerId, long requestItemId) =>
            Offers.FirstOrDefault(o => o.Id == offerId)?.Items.FirstOrDefault(l => l.BiddingRequestItemId == requestItemId)
                is { } line ? Id(line.Id) : "";
    }
}
