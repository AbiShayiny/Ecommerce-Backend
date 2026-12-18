using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class BiddingAwardRepository(ApplicationDbContext db, TimeProvider clock) : IBiddingAwardRepository
{
    public async Task<BiddingAwardResult> CreateAsync(Guid userId, long requestId,
        CreateBiddingAwardRequest input, CancellationToken cancellationToken, Guid? idempotencyKey = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var buyerId = await db.Buyers.AsNoTracking()
                .Where(x => x.ApplicationUserId == userId && x.ApplicationUser.IsActive)
                .Select(x => (int?)x.Id).SingleOrDefaultAsync(cancellationToken);
            if (buyerId is null) return new(BiddingAwardOutcome.BuyerIneligible);

            const string operation = "request-award";
            var selectionsForFingerprint = input.Items?.OrderBy(x => x.BiddingRequestItemId)
                .ThenBy(x => x.OfferId).Select(x => new { x.BiddingRequestItemId, x.OfferId }).ToArray() ?? [];
            var fingerprintPayload = JsonSerializer.Serialize(new
            {
                operation,
                requestId,
                requestRowVersion = Convert.ToBase64String(input.RequestRowVersion ?? []),
                items = selectionsForFingerprint
            });
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintPayload)));
            if (idempotencyKey is Guid key)
            {
                var prior = await db.Set<BiddingRequestMutationOutcome>().FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[BiddingRequestMutationOutcomes] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [BuyerId] = {buyerId.Value} AND [OperationType] = {operation} AND [IdempotencyKey] = {key}
                    """).SingleOrDefaultAsync(cancellationToken);
                if (prior is not null)
                {
                    if (prior.RequestFingerprint != fingerprint)
                        return new(BiddingAwardOutcome.Conflict, Error: "The idempotency key was used with a different award selection.");
                    return JsonSerializer.Deserialize<BiddingAwardResult>(prior.ResultPayload)
                        ?? new(BiddingAwardOutcome.Conflict, Error: "The stored award result is invalid.");
                }
            }

            if (requestId <= 0 || input.RequestRowVersion is not { Length: 8 } || input.Items is null || input.Items.Count == 0 ||
                input.Items.Count > BiddingRequest.ItemLimit)
                return new(BiddingAwardOutcome.Invalid, Error: "Request ID, row version, or award items are invalid.");
            if (input.Items.Select(x => x.BiddingRequestItemId).Distinct().Count() != input.Items.Count)
                return new(BiddingAwardOutcome.Invalid, Error: "Each request item may be awarded only once.");

            var request = await db.Set<BiddingRequest>()
                .Include(x => x.Items)
                .SingleOrDefaultAsync(x => x.Id == requestId && x.BuyerId == buyerId.Value, cancellationToken);
            if (request is null) return new(BiddingAwardOutcome.NotFound);
            if (!request.RowVersion.SequenceEqual(input.RequestRowVersion))
                return new(BiddingAwardOutcome.Conflict, Error: "The bidding request has changed.");
            var now = clock.GetUtcNow().ToUniversalTime();
            if (request.StatusAt(now) != BiddingRequestStatus.Closed || request.EndAtUtc is not DateTimeOffset end ||
                request.SettingsVersionId is not long settingsId)
                return new(BiddingAwardOutcome.Conflict, Error: "Only a closed request can be awarded.");
            var awardMinutes = await db.Set<ReverseBiddingSettingsVersion>().AsNoTracking()
                .Where(x => x.Id == settingsId).Select(x => (int?)x.AwardWindowMinutes)
                .SingleOrDefaultAsync(cancellationToken);
            if (awardMinutes is null || now < end || now >= end.AddMinutes(awardMinutes.Value))
                return new(BiddingAwardOutcome.Conflict, Error: "The configured award window has closed or is unavailable.");
            if (await db.Set<BiddingAward>().AnyAsync(x => x.BiddingRequestId == requestId, cancellationToken))
                return new(BiddingAwardOutcome.Conflict, Error: "This request already has a finalized award.");

            var requested = request.Items.ToDictionary(x => x.Id, x => x.Quantity);
            if (input.Items.Count != requested.Count || input.Items.Any(x => !requested.ContainsKey(x.BiddingRequestItemId)))
                return new(BiddingAwardOutcome.Invalid, Error: "The award must cover every request item exactly once.");

            var selections = input.Items.OrderBy(x => x.BiddingRequestItemId).ToArray();
            var offerIds = selections.Select(x => x.OfferId).Distinct().ToArray();
            var headers = await db.Set<BiddingOffer>().Where(x => offerIds.Contains(x.Id) &&
                    x.BiddingRequestId == requestId && x.Status == BiddingOfferStatus.Submitted)
                .Select(x => new { x.Id, x.Currency }).ToListAsync(cancellationToken);
            if (headers.Count != offerIds.Length)
                return new(BiddingAwardOutcome.Invalid, Error: "Each selected line must reference a submitted offer for this request.");
            var currencies = headers.Select(x => x.Currency).Distinct(StringComparer.Ordinal).ToArray();
            if (currencies.Length != 1)
                return new(BiddingAwardOutcome.Invalid, Error: "All awarded offer lines must use one compatible currency.");

            var selectedItemIds = selections.Select(x => x.BiddingRequestItemId).ToArray();
            var lines = await (from line in db.Set<BiddingOfferItem>()
                join offer in db.Set<BiddingOffer>() on line.BiddingOfferId equals offer.Id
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
            db.Set<BiddingAward>().Add(award);
            request.MarkAwarded(now);
            await db.SaveChangesAsync(cancellationToken);
            var result = new BiddingAwardResult(BiddingAwardOutcome.Success, ToResponse(award));
            if (idempotencyKey is Guid completedKey)
            {
                db.Set<BiddingRequestMutationOutcome>().Add(new(buyerId.Value, operation, completedKey,
                    requestId.ToString(System.Globalization.CultureInfo.InvariantCulture), fingerprint,
                    StatusCodes.Status201Created, JsonSerializer.Serialize(result), award.Id, now));
                await db.SaveChangesAsync(cancellationToken);
            }
            await tx.CommitAsync(cancellationToken);
            return result;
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

    public async Task<BiddingAwardOperationStatus> GetOperationAsync(Guid userId, Guid idempotencyKey,
        CancellationToken cancellationToken)
    {
        var row = await (from outcome in db.Set<BiddingRequestMutationOutcome>().AsNoTracking()
            join buyer in db.Buyers.AsNoTracking() on outcome.BuyerId equals buyer.Id
            where buyer.ApplicationUserId == userId && buyer.ApplicationUser.IsActive &&
                outcome.OperationType == "request-award" && outcome.IdempotencyKey == idempotencyKey
            select outcome).SingleOrDefaultAsync(cancellationToken);
        if (row is null) return new("unknown", "unknown", null, null, null, null);
        var result = JsonSerializer.Deserialize<BiddingAwardResult>(row.ResultPayload);
        if (result?.Outcome != BiddingAwardOutcome.Success || result.Award is null)
            return new("unknown", row.OperationType, null, null, null, null);
        return new("completed", row.OperationType, result.Award.BiddingRequestId,
            result.Award.Id, row.HttpStatusCode, result.Award);
    }

    public async Task<BiddingAwardReadResult> GetAsync(Guid userId, long requestId, CancellationToken cancellationToken)
    {
        if (requestId <= 0) return new(BiddingAwardOutcome.NotFound);
        var owned = await (from request in db.Set<BiddingRequest>().AsNoTracking()
            join buyer in db.Buyers.AsNoTracking() on request.BuyerId equals buyer.Id
            where request.Id == requestId && buyer.ApplicationUserId == userId && buyer.ApplicationUser.IsActive
            select request.Id).AnyAsync(cancellationToken);
        if (!owned) return new(BiddingAwardOutcome.NotFound);
        var award = await db.Set<BiddingAward>().AsNoTracking().Include(x => x.Items)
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
