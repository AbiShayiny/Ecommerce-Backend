using System.Data;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Order;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class BiddingOrderConversionRepository(ApplicationDbContext db, TimeProvider clock)
    : IBiddingOrderConversionRepository
{
    private const decimal MaximumOrderTotal = 9_999_999_999_999_999.99m;

    public async Task<BiddingOrderConversionResult> ConvertAsync(Guid buyerUserId, long requestId,
        ConvertBiddingAwardToOrdersRequest input, CancellationToken cancellationToken) =>
        await ConvertAsync(buyerUserId, Guid.NewGuid(), requestId, input, cancellationToken);

    public async Task<BiddingOrderConversionResult> ConvertAsync(Guid buyerUserId, Guid idempotencyKey,
        long requestId, ConvertBiddingAwardToOrdersRequest input, CancellationToken cancellationToken)
    {
        if (buyerUserId == Guid.Empty || idempotencyKey == Guid.Empty || requestId <= 0 ||
            input.PaymentMethod is not (PaymentMethod.OnlinePaymentAndCollect or PaymentMethod.PayOnCollection))
            return new(BiddingOrderConversionOutcome.Invalid, Error: "A supported payment method and valid request are required.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var fingerprint = Fingerprint(requestId, input.PaymentMethod);
            var prior = await db.BiddingConversionOutcomes.FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[BiddingConversionOutcomes] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [BuyerUserId] = {buyerUserId} AND [IdempotencyKey] = {idempotencyKey}
                    """).SingleOrDefaultAsync(cancellationToken);
            if (prior is not null)
            {
                if (prior.RequestFingerprint != fingerprint)
                    return new(BiddingOrderConversionOutcome.Conflict, Error: "The idempotency key was already used for a different conversion request.");
                var replay = JsonSerializer.Deserialize<BiddingOrderConversionResponse>(prior.ResponseJson);
                if (replay is null || replay.BiddingRequestId != requestId || replay.Orders is null || replay.Orders.Count == 0 ||
                    replay.Orders.Any(order => order.OrderId == Guid.Empty) ||
                    !await ConversionOrdersExistAsync(buyerUserId, prior.RequestId, replay, cancellationToken))
                    return new(BiddingOrderConversionOutcome.Conflict, Error: "The stored conversion result could not be verified.");
                await transaction.CommitAsync(cancellationToken);
                return new(BiddingOrderConversionOutcome.Success, replay);
            }

            var buyerId = await db.Buyers.AsNoTracking()
                .Where(buyer => buyer.ApplicationUserId == buyerUserId && buyer.ApplicationUser.IsActive)
                .Select(buyer => (int?)buyer.Id).SingleOrDefaultAsync(cancellationToken);
            if (buyerId is null) return new(BiddingOrderConversionOutcome.BuyerIneligible);

            var request = await db.Set<BiddingRequest>().AsNoTracking()
                .Where(x => x.Id == requestId && x.BuyerId == buyerId.Value)
                .Select(x => new { x.Id, x.Status, ItemCount = x.Items.Count })
                .SingleOrDefaultAsync(cancellationToken);
            if (request is null) return new(BiddingOrderConversionOutcome.NotFound);
            if (request.Status != BiddingRequestStatus.Awarded)
                return new(BiddingOrderConversionOutcome.Conflict, Error: "The request has not been finalized as awarded.");

            var award = await db.Set<BiddingAward>().FromSqlInterpolated($"""
                    SELECT * FROM [dbo].[BiddingAwards] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [BiddingRequestId] = {requestId}
                    """).Include(x => x.Items)
                .SingleOrDefaultAsync(cancellationToken);
            if (award is null) return new(BiddingOrderConversionOutcome.NotFound);
            var awardItems = award.Items.OrderBy(x => x.Id).ToArray();
            if (awardItems.Length == 0 || awardItems.Length != request.ItemCount ||
                awardItems.Select(x => x.BiddingRequestItemId).Distinct().Count() != request.ItemCount ||
                awardItems.Select(x => x.SupplierId).Any(x => x <= 0))
                return new(BiddingOrderConversionOutcome.Conflict, Error: "The persisted award is incomplete or inconsistent.");

            var groups = awardItems.GroupBy(x => x.SupplierId).OrderBy(x => x.Key).ToArray();
            var supplierIds = groups.Select(x => x.Key).ToArray();
            var existing = await db.Orders.Include(x => x.Payment).Include(x => x.BiddingItems)
                .Where(x => x.BiddingAwardId == award.Id).OrderBy(x => x.SupplierId).ToListAsync(cancellationToken);
            if (existing.Count > 0)
            {
                if (!IsCompleteConversion(existing,
                        groups.Select(x => new ExpectedSupplierGroup(x.Key, x.ToArray())).ToArray(),
                        award.Id, input.PaymentMethod, award.Currency))
                    return new(BiddingOrderConversionOutcome.Conflict,
                        Error: "An incomplete or incompatible conversion already exists.");
                var result = CreateResponse(requestId, award, existing);
                db.BiddingConversionOutcomes.Add(new BiddingConversionOutcome(buyerUserId, idempotencyKey,
                    requestId, fingerprint, JsonSerializer.Serialize(result), clock.GetUtcNow().ToUniversalTime()));
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new(BiddingOrderConversionOutcome.Success, result);
            }

            var suppliers = await db.Suppliers.AsNoTracking()
                .Where(supplier => supplierIds.Contains(supplier.Id) &&
                    supplier.ApprovalStatus == SupplierApprovalStatus.Approved && supplier.ApplicationUser.IsActive)
                .Select(supplier => new
                {
                    supplier.Id, supplier.CollectionAddress, supplier.CollectionDistrict,
                    supplier.CollectionInstructions, supplier.CollectionDetailsAttestedAtUtc
                }).ToListAsync(cancellationToken);
            var suppliersById = suppliers.ToDictionary(x => x.Id);
            if (suppliersById.Count != supplierIds.Length || suppliers.Any(x =>
                    !x.CollectionDetailsAttestedAtUtc.HasValue ||
                    string.IsNullOrWhiteSpace(x.CollectionAddress) ||
                    string.IsNullOrWhiteSpace(x.CollectionDistrict)))
                return new(BiddingOrderConversionOutcome.Conflict,
                    Error: "Every winning Supplier must remain approved, active, and collection-eligible.");

            var now = clock.GetUtcNow().ToUniversalTime();
            var orders = new List<OrderEntity>(groups.Length);
            foreach (var group in groups)
            {
                var lines = group.Select(BiddingOrderItem.Snapshot).ToArray();
                decimal total;
                try { total = lines.Aggregate(0m, (sum, line) => checked(sum + line.LineTotal)); }
                catch (OverflowException)
                {
                    return new(BiddingOrderConversionOutcome.Conflict, Error: "A Supplier order total overflowed.");
                }
                if (total <= 0 || total > MaximumOrderTotal || decimal.Round(total, 2) != total)
                    return new(BiddingOrderConversionOutcome.Conflict, Error: "A Supplier order total exceeds supported precision.");

                var supplier = suppliersById[group.Key];
                var pickup = new OrderPickupSnapshot(supplier.CollectionAddress!, supplier.CollectionDistrict!,
                    supplier.CollectionInstructions);
                orders.Add(OrderEntity.FromBiddingAward(buyerUserId, group.Key, award.Id, award.Currency,
                    input.PaymentMethod, lines, pickup, now));
            }

            decimal allOrderTotal;
            try { allOrderTotal = orders.Aggregate(0m, (sum, order) => checked(sum + order.Total)); }
            catch (OverflowException)
            {
                return new(BiddingOrderConversionOutcome.Conflict, Error: "The converted total overflowed.");
            }
            if (allOrderTotal != award.TotalAmount)
                return new(BiddingOrderConversionOutcome.Conflict, Error: "Converted totals do not match the award snapshot.");

            db.Orders.AddRange(orders);
            await db.SaveChangesAsync(cancellationToken);
            var response = CreateResponse(requestId, award, orders);
            db.BiddingConversionOutcomes.Add(new BiddingConversionOutcome(buyerUserId, idempotencyKey,
                requestId, fingerprint, JsonSerializer.Serialize(response), now));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(BiddingOrderConversionOutcome.Success, response);
        }
        catch (DbUpdateException)
        {
            try { await transaction.RollbackAsync(CancellationToken.None); }
            catch (InvalidOperationException) { }
            var awardId = await db.Set<BiddingAward>().AsNoTracking().Where(x => x.BiddingRequestId == requestId)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(CancellationToken.None);
            if (awardId is null) return new(BiddingOrderConversionOutcome.Conflict, Error: "The conversion conflicted with a concurrent update.");
            var existing = await db.Orders.AsNoTracking().Include(x => x.Payment).Include(x => x.BiddingItems)
                .Where(x => x.BiddingAwardId == awardId).OrderBy(x => x.SupplierId).ToListAsync(CancellationToken.None);
            var persistedAwardItems = await db.Set<BiddingAwardItem>().AsNoTracking()
                .Where(x => x.BiddingAwardId == awardId).ToListAsync(CancellationToken.None);
            var groups = persistedAwardItems.GroupBy(x => x.SupplierId)
                .Select(x => new ExpectedSupplierGroup(x.Key, x.ToArray())).ToArray();
            var persistedAward = await db.Set<BiddingAward>().AsNoTracking()
                .SingleAsync(x => x.Id == awardId, CancellationToken.None);
            if (existing.Count > 0 && groups.Length > 0 &&
                IsCompleteConversion(existing, groups, awardId.Value, input.PaymentMethod, persistedAward.Currency))
            {
                return new(BiddingOrderConversionOutcome.Success, CreateResponse(requestId, persistedAward, existing));
            }
            return new(BiddingOrderConversionOutcome.Conflict, Error: "The conversion conflicted with a concurrent update.");
        }
    }

    public async Task<BiddingConversionOperationStatus> GetOperationAsync(Guid buyerUserId, Guid idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (buyerUserId == Guid.Empty || idempotencyKey == Guid.Empty) return new("unknown");
        var outcome = await db.BiddingConversionOutcomes.AsNoTracking().SingleOrDefaultAsync(
            row => row.BuyerUserId == buyerUserId && row.IdempotencyKey == idempotencyKey, cancellationToken);
        if (outcome is null) return new("unknown");
        try
        {
            var result = JsonSerializer.Deserialize<BiddingOrderConversionResponse>(outcome.ResponseJson);
            return result is not null && result.BiddingRequestId == outcome.RequestId && result.Orders is not null && result.Orders.Count > 0 &&
                await ConversionOrdersExistAsync(buyerUserId, outcome.RequestId, result, cancellationToken)
                ? new("completed", result) : new("reconciliation-required");
        }
        catch (JsonException) { return new("reconciliation-required"); }
    }

    private async Task<bool> ConversionOrdersExistAsync(Guid buyerUserId, long requestId,
        BiddingOrderConversionResponse response, CancellationToken cancellationToken)
    {
        var ids = response.Orders.Select(order => order.OrderId).Distinct().ToArray();
        if (ids.Length != response.Orders.Count || ids.Any(id => id == Guid.Empty)) return false;
        var persisted = await db.Orders.AsNoTracking().Where(order => order.BuyerUserId == buyerUserId &&
                order.BiddingAwardId == response.AwardId && ids.Contains(order.Id))
            .Select(order => order.Id).ToListAsync(cancellationToken);
        return persisted.Count == ids.Length;
    }

    private static string Fingerprint(long requestId, PaymentMethod method) => $"v1:conversion:{requestId}:{(int)method}";

    private static bool IsCompleteConversion(IReadOnlyCollection<OrderEntity> orders,
        IReadOnlyCollection<ExpectedSupplierGroup> expected, long awardId, PaymentMethod method, string currency)
    {
        if (orders.Count != expected.Count || orders.Select(x => x.SupplierId).Distinct().Count() != orders.Count)
            return false;
        foreach (var group in expected)
        {
            var order = orders.SingleOrDefault(x => x.SupplierId == group.SupplierId);
            if (order is null || order.BiddingAwardId != awardId || order.PaymentMethod != method ||
                order.Currency != currency || order.Payment is null ||
                order.BiddingItems.Count != group.Items.Length ||
                !order.BiddingItems.Select(x => x.BiddingAwardItemId).Order()
                    .SequenceEqual(group.Items.Select(x => x.Id).Order()))
                return false;
            var linesById = order.BiddingItems.ToDictionary(x => x.BiddingAwardItemId);
            if (group.Items.Any(item => !linesById.TryGetValue(item.Id, out var line) ||
                    line.BiddingOfferId != item.BiddingOfferId ||
                    line.BiddingRequestItemId != item.BiddingRequestItemId || line.Quantity != item.Quantity ||
                    line.UnitPrice != item.UnitPrice || line.LineTotal != item.LineTotal))
                return false;
        }
        return true;
    }

    private sealed record ExpectedSupplierGroup(int SupplierId, BiddingAwardItem[] Items);

    private static BiddingOrderConversionResponse CreateResponse(long requestId, BiddingAward award,
        IReadOnlyCollection<OrderEntity> orders)
    {
        var ordered = orders.OrderBy(x => x.SupplierId).ToArray();
        decimal total = ordered.Aggregate(0m, (sum, order) => checked(sum + order.Total));
        var convertedAt = ordered.Min(x => x.CreatedAtUtc ?? award.AwardedAtUtc);
        return new(requestId, award.Id, BiddingOrderConversionStatus.Converted,
            award.Currency, total, convertedAt,
            ordered.Select(order => new BiddingConvertedOrderResponse(order.Id,
                order.PaymentState, order.Payment?.Status ?? PaymentStatus.Unpaid, order.Currency, order.Total,
                order.BiddingItems.OrderBy(item => item.BiddingRequestItemId).Select(item =>
                    new BiddingOrderLineResponse(item.BiddingAwardItemId, item.BiddingOfferId, item.BiddingRequestItemId,
                        item.Quantity, item.UnitPrice, item.LineTotal)).ToArray())).ToArray());
    }
}
