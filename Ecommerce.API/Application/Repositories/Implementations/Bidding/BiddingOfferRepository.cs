using System.Data;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class BiddingOfferRepository(ApplicationDbContext db, TimeProvider clock)
    : IBiddingOfferRepository
{
    public async Task<BiddingOfferSubmissionResult> SubmitAsync(
        Guid applicationUserId, long biddingRequestId, string currency,
        IReadOnlyCollection<BiddingOfferSubmissionLine> lines, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var supplierId = await SupplierBiddingOpportunityQueries
            .ApprovedActiveSupplierId(db, applicationUserId)
            .SingleOrDefaultAsync(cancellationToken);
        if (supplierId is null)
        {
            return new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.SupplierIneligible);
        }

        // Hold an update lock through commit so cancellation, deadline changes, and other
        // submissions for this request serialize with the eligibility decision.
        var request = await db.BiddingRequests.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[BiddingRequests] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {biddingRequestId}
            """).SingleOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.OpportunityNotFound);
        }

        var submittedIds = lines.Select(line => line.BiddingRequestItemId).ToArray();
        var eligibleCategoryIds = SupplierBiddingOpportunityQueries
            .EligibleCategoryIds(db, supplierId.Value);
        var requestItems = await db.BiddingRequestItems.AsNoTracking()
            .Where(item => item.BiddingRequestId == biddingRequestId &&
                submittedIds.Contains(item.Id) && eligibleCategoryIds.Contains(item.CategoryId))
            .Select(item => new RequestItemData(item.Id, item.Quantity))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        if (requestItems.Count != submittedIds.Length)
        {
            return new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.InvalidItems);
        }

        var submittedAtUtc = clock.GetUtcNow().ToUniversalTime();
        if (!request.CanAcceptBidsAt(submittedAtUtc))
        {
            return new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.OpportunityNotOpen);
        }

        BiddingOffer offer;
        try
        {
            var offerItems = lines.Select(line => BiddingOfferItem.Create(
                biddingRequestId, line.BiddingRequestItemId,
                requestItems[line.BiddingRequestItemId].Quantity, line.UnitPrice)).ToArray();
            offer = BiddingOffer.Submit(
                supplierId.Value, biddingRequestId, currency, submittedAtUtc, offerItems);
        }
        catch (ArgumentException)
        {
            return new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.InvalidOffer);
        }

        db.BiddingOffers.Add(offer);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsDuplicateOffer(exception))
        {
            return new BiddingOfferSubmissionResult(BiddingOfferSubmissionOutcome.Duplicate);
        }

        await transaction.CommitAsync(cancellationToken);
        return new BiddingOfferSubmissionResult(
            BiddingOfferSubmissionOutcome.Created, ToResponse(offer));
    }

    public async Task<SupplierBiddingOffersPage?> ListOwnAsync(
        Guid applicationUserId, SupplierBiddingOffersQuery query, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var supplierId = await SupplierBiddingOpportunityQueries
            .ApprovedActiveSupplierId(db, applicationUserId).SingleOrDefaultAsync(cancellationToken);
        if (supplierId is null) return null;

        var offers = db.BiddingOffers.AsNoTracking().Where(offer => offer.SupplierId == supplierId.Value);
        var totalCount = await offers.CountAsync(cancellationToken);
        var offset = checked((query.Page - 1) * query.PageSize);
        var rows = await (from offer in offers
            join request in db.BiddingRequests.AsNoTracking() on offer.BiddingRequestId equals request.Id
            orderby offer.CreatedAtUtc descending, offer.Id descending
            select new
            {
                offer.Id, offer.BiddingRequestId, offer.Status, offer.TotalAmount, offer.Currency,
                offer.CreatedAtUtc, offer.UpdatedAtUtc, RequestStatus = request.Status,
                request.StartAtUtc, request.EndAtUtc
            })
            .Skip(offset).Take(query.PageSize).ToListAsync(cancellationToken);
        var now = clock.GetUtcNow().ToUniversalTime();
        var items = rows.Select(row => new SupplierBiddingOfferSummary(
            row.Id, row.BiddingRequestId, row.Status, row.TotalAmount, row.Currency,
            row.CreatedAtUtc, row.UpdatedAtUtc,
            BiddingRequest.EffectiveStatusAt(row.RequestStatus, row.StartAtUtc, row.EndAtUtc, now),
            row.StartAtUtc, row.EndAtUtc))
            .ToArray();
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)query.PageSize);
        await transaction.CommitAsync(cancellationToken);
        return new SupplierBiddingOffersPage(items, query.Page, query.PageSize, totalCount, totalPages);
    }

    public async Task<SupplierBiddingOfferDetail?> GetOwnAsync(
        Guid applicationUserId, long offerId, CancellationToken cancellationToken)
    {
        if (offerId <= 0) return null;
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var supplierId = await SupplierBiddingOpportunityQueries
            .ApprovedActiveSupplierId(db, applicationUserId).SingleOrDefaultAsync(cancellationToken);
        if (supplierId is null) return null;

        var row = await (from offer in db.BiddingOffers.AsNoTracking()
            join request in db.BiddingRequests.AsNoTracking() on offer.BiddingRequestId equals request.Id
            where offer.Id == offerId && offer.SupplierId == supplierId.Value
            select new
            {
                Offer = offer, RequestStatus = request.Status, request.StartAtUtc, request.EndAtUtc
            }).SingleOrDefaultAsync(cancellationToken);
        if (row is null) return null;

        var itemResponses = await db.BiddingOfferItems.AsNoTracking()
            .Where(item => item.BiddingOfferId == offerId)
            .OrderBy(item => item.BiddingRequestItemId)
            .Select(item => new BiddingOfferItemResponse(
                item.BiddingRequestItemId, item.Quantity, item.UnitPrice, item.LineTotal))
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToDetail(row.Offer,
            BiddingRequest.EffectiveStatusAt(row.RequestStatus, row.StartAtUtc, row.EndAtUtc,
                clock.GetUtcNow().ToUniversalTime()),
            row.StartAtUtc, row.EndAtUtc, itemResponses);
    }

    public async Task<BiddingOfferMutationResult> UpdateOwnAsync(
        Guid applicationUserId, long offerId, byte[] rowVersion,
        IReadOnlyCollection<BiddingOfferSubmissionLine> lines, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var supplierId = await SupplierBiddingOpportunityQueries
            .ApprovedActiveSupplierId(db, applicationUserId).SingleOrDefaultAsync(cancellationToken);
        if (supplierId is null) return new(BiddingOfferMutationOutcome.SupplierIneligible);
        if (offerId <= 0) return new(BiddingOfferMutationOutcome.OfferNotFound);

        var requestId = await db.BiddingOffers.AsNoTracking()
            .Where(offer => offer.Id == offerId && offer.SupplierId == supplierId.Value)
            .Select(offer => (long?)offer.BiddingRequestId).SingleOrDefaultAsync(cancellationToken);
        if (requestId is null) return new(BiddingOfferMutationOutcome.OfferNotFound);
        var request = await LockRequestAsync(requestId.Value, cancellationToken);
        if (request is null) return new(BiddingOfferMutationOutcome.OfferNotFound);
        var offer = await LockOfferAsync(offerId, supplierId.Value, cancellationToken);
        if (offer is null) return new(BiddingOfferMutationOutcome.OfferNotFound);
        await db.Entry(offer).Collection(value => value.Items).LoadAsync(cancellationToken);
        if (!offer.RowVersion.SequenceEqual(rowVersion))
            return new(BiddingOfferMutationOutcome.ConcurrencyConflict);
        if (offer.Status != BiddingOfferStatus.Submitted)
            return new(BiddingOfferMutationOutcome.InvalidState);

        var now = clock.GetUtcNow().ToUniversalTime();
        if (!request.CanAcceptBidsAt(now)) return new(BiddingOfferMutationOutcome.OpportunityNotOpen);
        var requestItems = await LoadEligibleItemsAsync(
            request.Id, supplierId.Value, lines, cancellationToken);
        if (requestItems is null) return new(BiddingOfferMutationOutcome.InvalidItems);

        BiddingOfferItem[] offerItems;
        try
        {
            offerItems = lines.Select(line => BiddingOfferItem.Create(
                request.Id, line.BiddingRequestItemId,
                requestItems[line.BiddingRequestItemId].Quantity, line.UnitPrice)).ToArray();
            offer.Revise(now, offerItems);
        }
        catch (ArgumentException)
        {
            return new(BiddingOfferMutationOutcome.InvalidOffer);
        }

        db.Entry(offer).Property(value => value.RowVersion).OriginalValue = rowVersion;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(BiddingOfferMutationOutcome.ConcurrencyConflict);
        }
        await transaction.CommitAsync(cancellationToken);
        return new(BiddingOfferMutationOutcome.Updated, ToDetail(
            offer, request.StatusAt(now), request.StartAtUtc, request.EndAtUtc,
            offer.Items.OrderBy(item => item.BiddingRequestItemId).Select(item =>
                new BiddingOfferItemResponse(item.BiddingRequestItemId, item.Quantity,
                    item.UnitPrice, item.LineTotal)).ToArray()));
    }

    public async Task<BiddingOfferMutationResult> WithdrawOwnAsync(
        Guid applicationUserId, long offerId, byte[] rowVersion, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var supplierId = await SupplierBiddingOpportunityQueries
            .ApprovedActiveSupplierId(db, applicationUserId).SingleOrDefaultAsync(cancellationToken);
        if (supplierId is null) return new(BiddingOfferMutationOutcome.SupplierIneligible);
        if (offerId <= 0) return new(BiddingOfferMutationOutcome.OfferNotFound);

        var requestId = await db.BiddingOffers.AsNoTracking()
            .Where(offer => offer.Id == offerId && offer.SupplierId == supplierId.Value)
            .Select(offer => (long?)offer.BiddingRequestId).SingleOrDefaultAsync(cancellationToken);
        if (requestId is null) return new(BiddingOfferMutationOutcome.OfferNotFound);
        var request = await LockRequestAsync(requestId.Value, cancellationToken);
        if (request is null) return new(BiddingOfferMutationOutcome.OfferNotFound);
        var offer = await LockOfferAsync(offerId, supplierId.Value, cancellationToken);
        if (offer is null) return new(BiddingOfferMutationOutcome.OfferNotFound);
        if (!offer.RowVersion.SequenceEqual(rowVersion))
            return new(BiddingOfferMutationOutcome.ConcurrencyConflict);
        if (offer.Status != BiddingOfferStatus.Submitted)
            return new(BiddingOfferMutationOutcome.InvalidState);

        var now = clock.GetUtcNow().ToUniversalTime();
        if (!request.CanAcceptBidsAt(now)) return new(BiddingOfferMutationOutcome.OpportunityNotOpen);
        offer.Withdraw(now);
        db.Entry(offer).Property(value => value.RowVersion).OriginalValue = rowVersion;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(BiddingOfferMutationOutcome.ConcurrencyConflict);
        }
        await transaction.CommitAsync(cancellationToken);
        var itemResponses = await db.BiddingOfferItems.AsNoTracking()
            .Where(item => item.BiddingOfferId == offerId)
            .OrderBy(item => item.BiddingRequestItemId)
            .Select(item => new BiddingOfferItemResponse(
                item.BiddingRequestItemId, item.Quantity, item.UnitPrice, item.LineTotal))
            .ToListAsync(cancellationToken);
        return new(BiddingOfferMutationOutcome.Withdrawn, ToDetail(
            offer, request.StatusAt(now), request.StartAtUtc, request.EndAtUtc, itemResponses));
    }

    private Task<BiddingRequest?> LockRequestAsync(long requestId, CancellationToken cancellationToken) =>
        db.BiddingRequests.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[BiddingRequests] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {requestId}
            """).SingleOrDefaultAsync(cancellationToken);

    private Task<BiddingOffer?> LockOfferAsync(long offerId, int supplierId, CancellationToken cancellationToken) =>
        db.BiddingOffers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[BiddingOffers] WITH (UPDLOCK, HOLDLOCK)
            WHERE [Id] = {offerId} AND [SupplierId] = {supplierId}
            """).SingleOrDefaultAsync(cancellationToken);

    private async Task<Dictionary<long, RequestItemData>?> LoadEligibleItemsAsync(
        long requestId, int supplierId, IReadOnlyCollection<BiddingOfferSubmissionLine> lines,
        CancellationToken cancellationToken)
    {
        var ids = lines.Select(line => line.BiddingRequestItemId).ToArray();
        if (ids.Distinct().Count() != ids.Length) return null;
        var categories = SupplierBiddingOpportunityQueries.EligibleCategoryIds(db, supplierId);
        var items = await db.BiddingRequestItems.AsNoTracking()
            .Where(item => item.BiddingRequestId == requestId && ids.Contains(item.Id) &&
                categories.Contains(item.CategoryId))
            .Select(item => new RequestItemData(item.Id, item.Quantity))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        return items.Count == ids.Length ? items : null;
    }

    private static SupplierBiddingOfferDetail ToDetail(
        BiddingOffer offer, BiddingRequestStatus requestStatus,
        DateTimeOffset? startAtUtc, DateTimeOffset? endAtUtc,
        IReadOnlyList<BiddingOfferItemResponse> items) => new(
        offer.Id, offer.BiddingRequestId, offer.Status, offer.TotalAmount, offer.Currency,
        offer.CreatedAtUtc, offer.UpdatedAtUtc, offer.RowVersion, requestStatus,
        startAtUtc, endAtUtc, items);

    private static bool IsDuplicateOffer(DbUpdateException exception)
    {
        for (var current = exception.InnerException; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlException &&
                sqlException.Number is 2601 or 2627 &&
                sqlException.Message.Contains(
                    "UX_BiddingOffers_BiddingRequestId_SupplierId", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static BiddingOfferResponse ToResponse(BiddingOffer offer) => new(
        offer.Id, offer.BiddingRequestId, offer.Status, offer.TotalAmount, offer.Currency,
        offer.CreatedAtUtc, offer.RowVersion,
        offer.Items.OrderBy(item => item.BiddingRequestItemId)
            .Select(item => new BiddingOfferItemResponse(
                item.BiddingRequestItemId, item.Quantity, item.UnitPrice, item.LineTotal))
            .ToArray());

    private sealed record RequestItemData(long Id, int Quantity);
}
