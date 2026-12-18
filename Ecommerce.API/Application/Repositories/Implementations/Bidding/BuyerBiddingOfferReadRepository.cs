using System.Data;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class BuyerBiddingOfferReadRepository(ApplicationDbContext db, TimeProvider clock)
    : IBuyerBiddingOfferReadRepository
{
    public async Task<BuyerOfferReadResult> ListAsync(
        Guid applicationUserId, long biddingRequestId, BuyerBiddingOffersQuery query,
        CancellationToken cancellationToken)
    {
        if (biddingRequestId <= 0 || query.Page < 1 || query.PageSize is < 1 or > 100)
            return new(BuyerOfferReadOutcome.RequestNotFound);

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var access = await GetClosedOwnedRequestAsync(applicationUserId, biddingRequestId, cancellationToken);
        if (access.Outcome != BuyerOfferReadOutcome.Success) return new(access.Outcome);
        var request = access.Request!;
        var offers = db.Set<BiddingOffer>().AsNoTracking().Where(offer =>
            offer.BiddingRequestId == biddingRequestId && offer.Status == BiddingOfferStatus.Submitted);
        var total = await offers.CountAsync(cancellationToken);
        var offset = checked((query.Page - 1) * query.PageSize);
        var headers = await offers.OrderByDescending(offer => offer.CreatedAtUtc)
            .ThenByDescending(offer => offer.Id).Skip(offset).Take(query.PageSize)
            .Select(offer => new OfferHeader(offer.Id, offer.Status, offer.Currency,
                offer.TotalAmount, offer.CreatedAtUtc, offer.UpdatedAtUtc))
            .ToListAsync(cancellationToken);
        var ids = headers.Select(header => header.Id).ToArray();
        List<BuyerOfferItemSummaryWithOffer> lines;
        if (ids.Length == 0)
        {
            lines = [];
        }
        else
        {
            lines = await db.Set<BiddingOfferItem>().AsNoTracking()
                .Where(item => ids.Contains(item.BiddingOfferId))
                .OrderBy(item => item.BiddingOfferId).ThenBy(item => item.BiddingRequestItemId)
                .Select(item => new BuyerOfferItemSummaryWithOffer(item.BiddingOfferId,
                    new BuyerOfferItemSummary(item.BiddingRequestItemId, item.Quantity)))
                .ToListAsync(cancellationToken);
        }
        var byOffer = lines.GroupBy(line => line.OfferId)
            .ToDictionary(group => group.Key, group => group.Select(line => line.Item).ToArray());
        var page = headers.Select(header => new BuyerReceivedOfferSummary(
            header.Id, header.Status, header.Currency, header.TotalAmount,
            byOffer.GetValueOrDefault(header.Id)?.Length ?? 0,
            byOffer.GetValueOrDefault(header.Id) ?? [], header.CreatedAtUtc, header.UpdatedAtUtc))
            .ToArray();
        var totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)query.PageSize);
        await transaction.CommitAsync(cancellationToken);
        return new(BuyerOfferReadOutcome.Success, Page: new BuyerReceivedOffersPage(
            biddingRequestId, request.Status, request.StartAtUtc, request.EndAtUtc,
            page, query.Page, query.PageSize, total, totalPages));
    }

    public async Task<BuyerOfferReadResult> GetAsync(
        Guid applicationUserId, long biddingRequestId, long offerId,
        CancellationToken cancellationToken)
    {
        if (biddingRequestId <= 0 || offerId <= 0)
            return new(BuyerOfferReadOutcome.RequestNotFound);

        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var access = await GetClosedOwnedRequestAsync(applicationUserId, biddingRequestId, cancellationToken);
        if (access.Outcome != BuyerOfferReadOutcome.Success) return new(access.Outcome);
        var request = access.Request!;
        var header = await db.Set<BiddingOffer>().AsNoTracking()
            .Where(offer => offer.Id == offerId && offer.BiddingRequestId == biddingRequestId &&
                offer.Status == BiddingOfferStatus.Submitted)
            .Select(offer => new OfferHeader(offer.Id, offer.Status, offer.Currency,
                offer.TotalAmount, offer.CreatedAtUtc, offer.UpdatedAtUtc))
            .SingleOrDefaultAsync(cancellationToken);
        if (header is null) return new(BuyerOfferReadOutcome.OfferNotFound);

        var lines = await (
            from offerItem in db.Set<BiddingOfferItem>().AsNoTracking()
            join requestItem in db.Set<BiddingRequestItem>().AsNoTracking()
                on new { offerItem.BiddingRequestId, Id = offerItem.BiddingRequestItemId }
                equals new { requestItem.BiddingRequestId, requestItem.Id }
            where offerItem.BiddingOfferId == offerId
            orderby offerItem.BiddingRequestItemId
            select new BuyerReceivedOfferItemDetail(
                offerItem.BiddingRequestItemId, requestItem.Quantity, offerItem.Quantity,
                offerItem.UnitPrice, offerItem.LineTotal))
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(BuyerOfferReadOutcome.Success, Detail: new BuyerReceivedOfferDetail(
            header.Id, biddingRequestId, header.Status, header.Currency, header.TotalAmount,
            header.CreatedAtUtc, header.UpdatedAtUtc, lines));
    }

    public async Task<BuyerOfferReadResult> CompareAsync(
        Guid applicationUserId, long biddingRequestId, CancellationToken cancellationToken)
    {
        if (biddingRequestId <= 0) return new(BuyerOfferReadOutcome.RequestNotFound);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var access = await GetClosedOwnedRequestAsync(applicationUserId, biddingRequestId, cancellationToken);
        if (access.Outcome != BuyerOfferReadOutcome.Success) return new(access.Outcome);
        var request = access.Request!;

        var requestedItems = await db.Set<BiddingRequestItem>().AsNoTracking()
            .Where(item => item.BiddingRequestId == biddingRequestId)
            .OrderBy(item => item.DisplayOrder).ThenBy(item => item.Id)
            .Select(item => new RequestedItem(item.Id, item.Quantity))
            .ToListAsync(cancellationToken);
        var quoteRows = await (
            from offer in db.Set<BiddingOffer>().AsNoTracking()
            join offerItem in db.Set<BiddingOfferItem>().AsNoTracking()
                on offer.Id equals offerItem.BiddingOfferId
            where offer.BiddingRequestId == biddingRequestId &&
                offer.Status == BiddingOfferStatus.Submitted
            orderby offerItem.BiddingRequestItemId, offer.Currency, offer.Id
            select new QuoteRow(offer.Id, offer.Status, offer.Currency,
                offerItem.BiddingRequestItemId, offerItem.Quantity,
                offerItem.UnitPrice, offerItem.LineTotal))
            .ToListAsync(cancellationToken);
        var quotesByItem = quoteRows.GroupBy(row => row.BiddingRequestItemId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var comparisons = requestedItems.Select(item =>
        {
            var quotes = quotesByItem.TryGetValue(item.Id, out var itemQuotes)
                ? itemQuotes
                : Array.Empty<QuoteRow>();
            var compatibleQuotes = quotes.Where(row => row.Quantity == item.Quantity)
                .GroupBy(row => row.Currency, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new BuyerOfferCurrencyGroup(group.Key,
                    group.OrderBy(row => row.OfferId)
                        .Select(row => new BuyerOfferItemQuote(row.OfferId, row.Status,
                            row.Currency, row.Quantity, row.UnitPrice, row.LineTotal, true))
                        .ToArray()))
                .ToArray();
            var incompatibleQuotes = quotes.Where(row => row.Quantity != item.Quantity)
                .OrderBy(row => row.Currency, StringComparer.Ordinal).ThenBy(row => row.OfferId)
                .Select(row => new BuyerOfferItemQuote(row.OfferId, row.Status, row.Currency,
                    row.Quantity, row.UnitPrice, row.LineTotal, false))
                .ToArray();
            return new BuyerOfferItemComparison(item.Id, item.Quantity,
                compatibleQuotes, incompatibleQuotes);
        }).ToArray();
        await transaction.CommitAsync(cancellationToken);
        return new(BuyerOfferReadOutcome.Success, Comparison: new BuyerBiddingOfferComparison(
            biddingRequestId, request.Status, request.StartAtUtc, request.EndAtUtc, comparisons));
    }

    private async Task<RequestAccess> GetClosedOwnedRequestAsync(
        Guid applicationUserId, long biddingRequestId, CancellationToken cancellationToken)
    {
        var buyerId = await db.Buyers.AsNoTracking()
            .Where(buyer => buyer.ApplicationUserId == applicationUserId && buyer.ApplicationUser.IsActive)
            .Select(buyer => (int?)buyer.Id).SingleOrDefaultAsync(cancellationToken);
        if (buyerId is null) return new(BuyerOfferReadOutcome.BuyerIneligible);

        var row = await db.Set<BiddingRequest>().AsNoTracking()
            .Where(request => request.Id == biddingRequestId && request.BuyerId == buyerId.Value)
            .Select(request => new RequestHeader(request.Status, request.StartAtUtc, request.EndAtUtc))
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null) return new(BuyerOfferReadOutcome.RequestNotFound);

        var effectiveStatus = BiddingRequest.EffectiveStatusAt(
            row.Status, row.StartAtUtc, row.EndAtUtc, clock.GetUtcNow().ToUniversalTime());
        if (effectiveStatus != BiddingRequestStatus.Closed)
            return new(BuyerOfferReadOutcome.RequestNotClosed);
        return new(BuyerOfferReadOutcome.Success,
            new RequestHeader(effectiveStatus, row.StartAtUtc, row.EndAtUtc));
    }

    private sealed record RequestAccess(BuyerOfferReadOutcome Outcome, RequestHeader? Request = null);
    private sealed record RequestHeader(BiddingRequestStatus Status, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc);
    private sealed record OfferHeader(long Id, BiddingOfferStatus Status, string Currency,
        decimal TotalAmount, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);
    private sealed record RequestedItem(long Id, int Quantity);
    private sealed record QuoteRow(long OfferId, BiddingOfferStatus Status, string Currency,
        long BiddingRequestItemId, int Quantity, decimal UnitPrice, decimal LineTotal);
}
