using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Implementations.Order;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Order;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;
using OrderEntity = Ecommerce_Backend.Domain.Entities.Order.Order;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public sealed partial class BiddingRequestService
{
    public async Task<BiddingAwardResult> AwardAsync(int buyerId, long id, ConfirmBiddingAward input,
        AuthenticatedJwtAccount account, CancellationToken cancellationToken)
    {
        if (input.RequestRowVersion is not { Length: 8 } || input.PaymentMethod is not { } method || !Enum.IsDefined(method) ||
            input.Allocations is not { Length: > 0 and <= BiddingRequest.ItemLimit } ||
            input.Allocations.Any(line => line is null || line.BiddingRequestItemId <= 0 || line.SupplierBidId <= 0 ||
                line.SupplierBidItemId <= 0 || line.LatestRevisionNumber <= 0 || line.QuotationRowVersion is not { Length: 8 }))
            return new(BiddingRequestOutcome.Invalid, Error: "Supply complete allocations, valid row versions and a payment method.");

        try
        {
            await using var transaction = await repository.BeginWriteAsync(cancellationToken);
            if (input.OperationId == Guid.Empty)
                return new(BiddingRequestOutcome.Invalid, Error: "Supply a non-empty operation identifier.");
            var requestHash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input));
            var receipt = await db.BiddingOperationReceipts.FromSqlInterpolated($"""
                SELECT * FROM dbo.BiddingOperationReceipts WITH (UPDLOCK, HOLDLOCK)
                WHERE OperationId = {input.OperationId}
                """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            if (receipt is not null)
            {
                if (receipt.BuyerUserId != account.UserId || receipt.BiddingRequestId != id ||
                    !CryptographicOperations.FixedTimeEquals(receipt.RequestHash, requestHash))
                    return AwardConflict("The operation identifier was already used for another request.");
                var prior = await db.BiddingAwards.AsNoTracking().Where(row => row.Id == receipt.AwardId)
                    .Include(row => row.Items).Include(row => row.Orders).AsSplitQuery().SingleOrDefaultAsync(cancellationToken);
                return prior is null ? AwardConflict("The saved award receipt could not be verified.") :
                    new(BiddingRequestOutcome.Success, ToAwardResponse(prior));
            }
            var (window, outcome) = await FindAwardWindowAsync(buyerId, id, cancellationToken);
            if (window is null)
                return outcome == BiddingRequestOutcome.Missing ? new(outcome) : AwardConflict("The award window is unavailable.");

            var request = window.Request;
            if (!request.RowVersion.AsSpan().SequenceEqual(input.RequestRowVersion) ||
                await db.BiddingAwards.AnyAsync(award => award.BiddingRequestId == id, cancellationToken))
                return AwardConflict("The request changed or has already been awarded.");
            var currency = configuration["Checkout:Currency"];
            if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
                return AwardConflict("Order currency is unavailable.");

            var required = ReadRequirements(request);
            if (!input.Allocations.Select(line => line.BiddingRequestItemId).Order().SequenceEqual(required.Select(item => item.Id).Order()))
                return new(BiddingRequestOutcome.Invalid, Error: "Select each requested item exactly once.");

            // Match checkout's account-before-product lock order after taking the bidding request lock.
            var owner = await db.Users.FromSqlInterpolated($"""
                SELECT * FROM dbo.AspNetUsers WITH (UPDLOCK, HOLDLOCK) WHERE Id = {account.UserId}
                """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            if (owner is null || !owner.IsActive || owner.TokenVersion != account.TokenVersion ||
                (owner.LockoutEnabled && owner.LockoutEnd >= window.ObservedAt))
                return AwardConflict("The buyer account changed.");
            var roles = await (from membership in db.UserRoles
                join role in db.Roles on membership.RoleId equals role.Id
                where membership.UserId == account.UserId
                select role.Name).Take(2).ToArrayAsync(cancellationToken);
            if (roles.Length != 1 || roles[0] != UserRoles.Buyer ||
                !await db.Buyers.AnyAsync(buyer => buyer.Id == buyerId && buyer.ApplicationUserId == account.UserId, cancellationToken))
                return AwardConflict("The buyer account changed.");

            var bidIds = input.Allocations.Select(line => line.SupplierBidId).Distinct().ToArray();
            var lineIds = input.Allocations.Select(line => line.SupplierBidItemId).Distinct().ToArray();
            var productIds = await (from bid in db.SupplierBids
                where bid.BiddingRequestId == id && bidIds.Contains(bid.Id)
                from line in bid.Items
                where lineIds.Contains(line.Id)
                select line.ProductId).Distinct().Order().ToArrayAsync(cancellationToken);

            var lockedStock = new Dictionary<int, int>(productIds.Length);
            foreach (var productId in productIds)
            {
                var product = await inventory.LockForCheckoutAsync(productId, cancellationToken);
                if (product is null)
                    return AwardConflict("A selected product is unavailable.");
                lockedStock.Add(productId, product.StockQuantity);
            }

            var selected = new List<(BiddingAwardItem Item, string BusinessName)>(required.Length);
            var eligibilityTime = clock.GetUtcNow().ToUniversalTime();
            await foreach (var (raw, evaluated) in ReadAwardEligibilityAsync(
                window with { ObservedAt = eligibilityTime }, required, cancellationToken, bidIds))
            {
                foreach (var selection in input.Allocations.Where(line => line.SupplierBidId == raw.Id))
                {
                    var line = evaluated.Items.SingleOrDefault(item => item.SupplierBidItemId == selection.SupplierBidItemId &&
                        item.BiddingRequestItemId == selection.BiddingRequestItemId);
                    if (line is not { IsEligible: true } || raw.RevisionNumber != selection.LatestRevisionNumber ||
                        !raw.RowVersion.AsSpan().SequenceEqual(selection.QuotationRowVersion))
                        return AwardConflict("A selected quotation changed or is no longer eligible.");

                    selected.Add((new BiddingAwardItem
                    {
                        BiddingRequestItemId = line.BiddingRequestItemId, SupplierBidId = raw.Id,
                        SupplierBidItemId = line.SupplierBidItemId, RevisionNumber = raw.RevisionNumber,
                        SupplierId = raw.SupplierId, ProductId = line.OfferedProductId, ProductName = line.ProductName!,
                        Quantity = line.OfferedQuantity, UnitPrice = line.NegotiatedUnitPrice, LineTotal = line.NegotiatedLineTotal
                    }, raw.BusinessName));
                }
            }

            if (selected.Count != required.Length)
                return AwardConflict("A selected quotation is withdrawn, missing or belongs to another request.");

            var groups = selected.GroupBy(line => line.Item.SupplierId).OrderBy(group => group.Key).ToArray();
            if (groups.Any(group => group.Sum(line => line.Item.LineTotal) > BiddingRequest.MaximumBudget))
                return AwardConflict("A supplier order exceeds the supported total.");

            var demands = selected.GroupBy(line => line.Item.ProductId).OrderBy(group => group.Key)
                .Select(group => (ProductId: group.Key, Quantity: group.Sum(line => (long)line.Item.Quantity))).ToArray();
            if (demands.Any(demand => demand.Quantity > lockedStock[demand.ProductId]))
                return AwardConflict("Insufficient inventory for the selected basket.");

            foreach (var demand in demands)
            {
                if (!await inventory.TryConsumeCheckoutStockAsync(demand.ProductId, (int)demand.Quantity, cancellationToken))
                    return AwardConflict("Insufficient inventory for the selected basket.");
            }

            var supplierIds = groups.Select(group => group.Key).ToArray();
            var suppliers = await db.Suppliers.AsNoTracking().Where(supplier => supplierIds.Contains(supplier.Id))
                .Select(supplier => new { supplier.Id, supplier.CollectionAddress, supplier.CollectionDistrict,
                    supplier.CollectionInstructions, supplier.CollectionDetailsAttestedAtUtc }).ToDictionaryAsync(supplier => supplier.Id, cancellationToken);
            var now = clock.GetUtcNow().ToUniversalTime();
            if (!BiddingAwardEligibility.IsWindowOpen(request, window.Deadline, now))
                return AwardConflict("The award window elapsed.");

            var award = new BiddingAward { BiddingRequestId = id, AwardedByUserId = account.UserId, AwardedAtUtc = now,
                Currency = currency, MerchandiseTotal = selected.Sum(line => line.Item.LineTotal) };
            foreach (var group in groups)
            {
                var supplier = suppliers[group.Key];
                var pickup = supplier.CollectionDetailsAttestedAtUtc.HasValue &&
                    !string.IsNullOrWhiteSpace(supplier.CollectionAddress) && !string.IsNullOrWhiteSpace(supplier.CollectionDistrict)
                    ? new OrderPickupSnapshot(supplier.CollectionAddress, supplier.CollectionDistrict, supplier.CollectionInstructions) : null;
                var lines = group.OrderBy(line => line.Item.BiddingRequestItemId).Select(line => line.Item).ToArray();
                var order = OrderEntity.FromCheckout(account.UserId, group.Key, currency, method, null,
                    lines.GroupBy(line => line.ProductId).SelectMany(product => product.Select((line, index) =>
                        new OrderItem(line.ProductId, line.ProductName, line.Quantity, line.UnitPrice, index)))
                        .ToArray(), pickup, now);
                award.Orders.Add(new BiddingOrderLink { SupplierId = group.Key, SupplierBusinessName = group.First().BusinessName,
                    OrderId = order.Id, Order = order });
                foreach (var line in lines)
                    award.Items.Add(line);
            }
            db.BiddingAwards.Add(award);
            request.Award(now);
            db.BiddingOperationReceipts.Add(new()
            {
                OperationId = input.OperationId, BuyerUserId = account.UserId, BiddingRequestId = id,
                RequestHash = requestHash, AwardId = award.Id, CompletedAtUtc = now
            });
            await repository.SaveAsync(cancellationToken);
            await notifications.AwardEventsAsync(award, cancellationToken);
            if (clock.GetUtcNow() >= window.Deadline)
                return AwardConflict("The award window elapsed before commit.");
            await transaction.CommitAsync(cancellationToken);
            return new(BiddingRequestOutcome.Success, ToAwardResponse(award));
        }
        catch (DbUpdateConcurrencyException)
        {
            return AwardConflict("The request changed while confirming the award.");
        }
        catch (Exception exception) when (exception is SqlException { Number: 1205 } ||
            exception is DbUpdateException { InnerException: SqlException { Number: 1205 } })
        {
            return AwardConflict("Inventory or the request changed concurrently. Refresh and retry.");
        }
    }

    public async Task<BiddingAwardResponse?> GetAwardAsync(int buyerId, long id, CancellationToken cancellationToken)
    {
        var award = await db.BiddingAwards.AsNoTracking().Where(award => award.BiddingRequestId == id &&
                db.BiddingRequests.Any(request => request.Id == id && request.BuyerId == buyerId))
            .Include(award => award.Items).Include(award => award.Orders).AsSplitQuery().SingleOrDefaultAsync(cancellationToken);
        return award is null ? null : ToAwardResponse(award);
    }

    public async Task<BiddingGeneratedOrders?> GetAwardOrdersAsync(int buyerId, Guid userId, long id, CancellationToken cancellationToken)
    {
        var awardId = await db.BiddingAwards.AsNoTracking().Where(award => award.BiddingRequestId == id &&
                db.BiddingRequests.Any(request => request.Id == id && request.BuyerId == buyerId))
            .Select(award => (Guid?)award.Id).SingleOrDefaultAsync(cancellationToken);
        if (awardId is null)
            return null;

        var source = db.Orders.Where(order =>
            db.BiddingOrderLinks.Any(link => link.BiddingAwardId == awardId && link.OrderId == order.Id));
        var orders = await new OrderReadRepository(db).OwnedDetails(userId, source).ToArrayAsync(cancellationToken);
        return new(awardId.Value, id, orders);
    }

    internal static BiddingAwardResponse ToAwardResponse(BiddingAward award) =>
        new(award.Id, award.BiddingRequestId, award.AwardedAtUtc, award.Currency, award.MerchandiseTotal,
            award.Orders.OrderBy(link => link.SupplierId).Select(link =>
            {
                var items = award.Items.Where(line => line.SupplierId == link.SupplierId).OrderBy(line => line.BiddingRequestItemId)
                    .Select(line => new BiddingAwardLine(line.BiddingRequestItemId, line.SupplierBidId, line.SupplierBidItemId,
                        line.RevisionNumber, line.ProductId, line.ProductName, line.Quantity, line.UnitPrice, line.LineTotal)).ToArray();
                return new BiddingAwardSupplier(link.SupplierId, link.SupplierBusinessName, link.OrderId, items.Sum(line => line.LineTotal), items);
            }).ToArray());

    private static BiddingAwardResult AwardConflict(string error) => new(BiddingRequestOutcome.Conflict, Error: error);
}
