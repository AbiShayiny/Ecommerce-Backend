using System.Data;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class BiddingAwardRepository(ApplicationDbContext db, TimeProvider clock) : IBiddingAwardRepository
{
    public async Task<BiddingAwardResult> CreateAsync(Guid userId, long requestId,
        CreateBiddingAwardRequest input, CancellationToken cancellationToken)
    {
        if (requestId <= 0 || input.RequestRowVersion.Length != 8 || input.Items.Count == 0 ||
            input.Items.Count > BiddingRequest.ItemLimit)
            return new(BiddingAwardOutcome.Invalid, Error: "Request ID, row version, or award items are invalid.");
        if (input.Items.Select(x => x.BiddingRequestItemId).Distinct().Count() != input.Items.Count)
            return new(BiddingAwardOutcome.Invalid, Error: "Each request item may be awarded only once.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var buyerId = await db.Buyers.AsNoTracking()
                .Where(x => x.ApplicationUserId == userId && x.ApplicationUser.IsActive)
                .Select(x => (int?)x.Id).SingleOrDefaultAsync(cancellationToken);
            if (buyerId is null) return new(BiddingAwardOutcome.BuyerIneligible);

            var request = await db.BiddingRequests
                .Include(x => x.Items)
                .SingleOrDefaultAsync(x => x.Id == requestId && x.BuyerId == buyerId.Value, cancellationToken);
            if (request is null) return new(BiddingAwardOutcome.NotFound);
            if (!request.RowVersion.SequenceEqual(input.RequestRowVersion))
                return new(BiddingAwardOutcome.Conflict, Error: "The bidding request has changed.");
            var now = clock.GetUtcNow().ToUniversalTime();
            if (request.StatusAt(now) != BiddingRequestStatus.Closed || request.EndAtUtc is not DateTimeOffset end ||
                request.SettingsVersionId is not long settingsId)
                return new(BiddingAwardOutcome.Conflict, Error: "Only a closed request can be awarded.");
            var awardMinutes = await db.ReverseBiddingSettingsVersions.AsNoTracking()
                .Where(x => x.Id == settingsId).Select(x => (int?)x.AwardWindowMinutes)
                .SingleOrDefaultAsync(cancellationToken);
            if (awardMinutes is null || now < end || now >= end.AddMinutes(awardMinutes.Value))
                return new(BiddingAwardOutcome.Conflict, Error: "The configured award window has closed or is unavailable.");
            if (await db.BiddingAwards.AnyAsync(x => x.BiddingRequestId == requestId, cancellationToken))
                return new(BiddingAwardOutcome.Conflict, Error: "This request already has a finalized award.");

            var requested = request.Items.ToDictionary(x => x.Id, x => x.Quantity);
            if (input.Items.Count != requested.Count || input.Items.Any(x => !requested.ContainsKey(x.BiddingRequestItemId)))
                return new(BiddingAwardOutcome.Invalid, Error: "The award must cover every request item exactly once.");

            var selections = input.Items.OrderBy(x => x.BiddingRequestItemId).ToArray();
            var offerIds = selections.Select(x => x.OfferId).Distinct().ToArray();
            var headers = await db.BiddingOffers.Where(x => offerIds.Contains(x.Id) &&
                    x.BiddingRequestId == requestId && x.Status == BiddingOfferStatus.Submitted)
                .Select(x => new { x.Id, x.Currency }).ToListAsync(cancellationToken);
            if (headers.Count != offerIds.Length)
                return new(BiddingAwardOutcome.Invalid, Error: "Each selected line must reference a submitted offer for this request.");
            var currencies = headers.Select(x => x.Currency).Distinct(StringComparer.Ordinal).ToArray();
            if (currencies.Length != 1)
                return new(BiddingAwardOutcome.Invalid, Error: "All awarded offer lines must use one compatible currency.");

            var selectedItemIds = selections.Select(x => x.BiddingRequestItemId).ToArray();
            var lines = await (from line in db.BiddingOfferItems
                join offer in db.BiddingOffers on line.BiddingOfferId equals offer.Id
                where line.BiddingRequestId == requestId && offer.BiddingRequestId == requestId &&
                    selectedItemIds.Contains(line.BiddingRequestItemId) && offerIds.Contains(line.BiddingOfferId)
                select new { line.BiddingOfferId, line.BiddingRequestItemId, line.Quantity,
                    line.UnitPrice, line.LineTotal, offer.SupplierId })
                .ToListAsync(cancellationToken);
            var lineByPair = lines.ToDictionary(x => (x.BiddingOfferId, x.BiddingRequestItemId));
            var snapshots = new List<BiddingAwardItem>(selections.Length);
            foreach (var selection in selections)
            {
                if (!lineByPair.TryGetValue((selection.OfferId, selection.BiddingRequestItemId), out var line) ||
                    line.Quantity != requested[selection.BiddingRequestItemId])
                    return new(BiddingAwardOutcome.Invalid, Error: "Selected offers must contain the complete requested quantity for each item.");
                snapshots.Add(BiddingAwardItem.Snapshot(requestId, selection.BiddingRequestItemId,
                    selection.OfferId, line.SupplierId, line.Quantity, line.UnitPrice, line.LineTotal));
            }

            var award = BiddingAward.Create(requestId, currencies[0], now, snapshots);
            db.BiddingAwards.Add(award);
            request.MarkAwarded(now);
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return new(BiddingAwardOutcome.Success, ToResponse(award));
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(BiddingAwardOutcome.Conflict, Error: "The request changed concurrently; reload and retry.");
        }
        catch (DbUpdateException)
        {
            return new(BiddingAwardOutcome.Conflict, Error: "The award conflicts with a concurrent or finalized change.");
        }
    }

    public async Task<BiddingAwardReadResult> GetAsync(Guid userId, long requestId, CancellationToken cancellationToken)
    {
        if (requestId <= 0) return new(BiddingAwardOutcome.NotFound);
        var owned = await (from request in db.BiddingRequests.AsNoTracking()
            join buyer in db.Buyers.AsNoTracking() on request.BuyerId equals buyer.Id
            where request.Id == requestId && buyer.ApplicationUserId == userId && buyer.ApplicationUser.IsActive
            select request.Id).AnyAsync(cancellationToken);
        if (!owned) return new(BiddingAwardOutcome.NotFound);
        var award = await db.BiddingAwards.AsNoTracking().Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.BiddingRequestId == requestId, cancellationToken);
        return award is null ? new(BiddingAwardOutcome.NotFound)
            : new(BiddingAwardOutcome.Success, ToResponse(award));
    }

    private static BiddingAwardResponse ToResponse(BiddingAward award) => new(
        award.Id, award.BiddingRequestId, BiddingAwardStatus.Finalized, award.AwardedAtUtc,
        award.Currency, award.TotalAmount,
        award.Items.OrderBy(x => x.BiddingRequestItemId).Select(x => new BiddingAwardItemResponse(
            x.BiddingRequestItemId, x.BiddingOfferId, x.Quantity, x.UnitPrice, x.LineTotal)).ToArray(),
        award.RowVersion);
}
