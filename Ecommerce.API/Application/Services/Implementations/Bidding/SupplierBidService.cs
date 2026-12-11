using System.Security.Claims;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using Ecommerce_Backend.Infrastructure.Data;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

public enum SupplierBidOutcome { Success, Missing, Invalid, Conflict, Ineligible }

public sealed record SupplierBidResult(SupplierBidOutcome Outcome, SupplierBidResponse? Bid = null, string? Error = null);

public sealed record SupplierRankingFeedbackResult(SupplierBidOutcome Outcome,
    SupplierRankingFeedbackResponse? Feedback = null, string? Error = null);

public sealed class SupplierBidService(
    ISupplierBidRepository bids, IBiddingRequestRepository requests, ICategoryService categories,
    ISupplierIdentityService identity, ISupplierEligibilityService eligibility,
    IJwtAccountStateReader accountState, TimeProvider clock, BiddingNotificationWriter notifications, ApplicationDbContext db)
{
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    public async Task<int?> ResolveSupplierAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var supplier = await identity.ResolveAsync(principal, ct);
        return eligibility.Evaluate(supplier, SupplierEligibilityOperation.ParticipateInBidding).IsAllowed
            ? supplier.SupplierId : null;
    }

    public async Task<SupplierBiddingPage<SupplierRequestSummary>> ListRequestsAsync(int supplier, SupplierBiddingQuery query,
        CancellationToken ct) => await bids.ListRequestsAsync(supplier, await PublicCategoriesAsync(ct), query, clock.GetUtcNow(), ct);

    public async Task<SupplierRequestDetail?> GetRequestAsync(int supplier, long id, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var request = await bids.FindOpenRequestAsync(id, now, ct);
        if (request is null)
            return null;

        var categoryIds = await PublicCategoriesAsync(ct);
        if (categoryIds.Length == 0)
            return null;

        var stock = await bids.EligibleStockByCategoryAsync(supplier, categoryIds, ct);
        var items = request.Items.OrderBy(item => item.DisplayOrder).ThenBy(item => item.Id)
            .Select(item => new SupplierRequestItem(item.Id, item.CategoryId, item.ReferenceProductId, item.ProductName,
                item.Quantity, item.Specifications, item.TargetBudget, stock.GetValueOrDefault(item.CategoryId) >= item.Quantity))
            .ToArray();
        var applicable = items.Count(item => item.CanQuote);
        if (applicable == 0 || !request.CanAcceptBidsAt(clock.GetUtcNow()))
            return null;

        var own = await bids.FindOwnBidForRequestAsync(supplier, id, ct);
        var observedAt = clock.GetUtcNow();
        if (!request.CanAcceptBidsAt(observedAt))
            return null;

        return new(new(request.Id, request.Title, request.StartAtUtc, request.EndAtUtc, items.Length, applicable),
            request.TargetBudget, items, own is null ? null : ToResponse(own, request, observedAt));
    }

    public async Task<SupplierBiddingPage<SupplierBidResponse>> ListOwnAsync(int supplier, SupplierBiddingQuery query,
        CancellationToken ct)
    {
        var (items, total) = await bids.ListOwnAsync(supplier, query, ct);
        var now = clock.GetUtcNow();
        return new(items.Select(bid => ToResponse(bid, bid.Request, now)).ToArray(), query.Page, query.PageSize, total);
    }

    public async Task<SupplierBidResponse?> GetOwnBidAsync(int supplier, long bidId, CancellationToken ct)
    {
        if (bidId <= 0) return null;
        var bid = await bids.FindOwnBidAsync(supplier, bidId, includeItems: true, ct);
        return bid is null ? null : ToResponse(bid, bid.Request, clock.GetUtcNow());
    }

    public async Task<SupplierRankingFeedbackResult> GetRankingFeedbackAsync(int supplier, long bidId,
        ClaimsPrincipal principal, AuthenticatedJwtAccount account, CancellationToken ct)
    {
        // Resolve ownership before acquiring the parent lock, using the same order as quotation mutations.
        var requestId = await bids.FindOwnRequestIdAsync(supplier, bidId, ct);
        if (requestId is null)
            return new(SupplierBidOutcome.Missing);

        await using var transaction = await bids.BeginWriteAsync(ct);
        var request = await requests.FindForUpdateAsync(requestId.Value, ct);
        if (request is null)
            return new(SupplierBidOutcome.Missing);
        if (!await IsCurrentAsync(supplier, principal, account, ct))
            return new(SupplierBidOutcome.Ineligible);

        var bid = await bids.FindOwnBidAsync(supplier, bidId, includeItems: false, ct);
        if (bid is null)
            return new(SupplierBidOutcome.Missing);
        if (bid.Status != SupplierBidStatus.Active)
            return new(SupplierBidOutcome.Conflict, Error: "Ranking feedback requires an active quotation.");
        if (!request.CanAcceptBidsAt(clock.GetUtcNow()))
            return FeedbackClosed();

        var ranking = new BiddingQuotationRanking(BiddingRequestService.ReadRequirements(request), new(), bidId);
        await foreach (var quotation in requests.ReadComparisonQuotationsAsync(request.Id, ct))
            ranking.Observe(quotation);

        if (ranking.PrepareFeedback())
        {
            await foreach (var quotation in requests.ReadComparisonQuotationsAsync(request.Id, ct))
                ranking.CompareForFeedback(quotation);
        }

        var feedback = ranking.ToSupplierFeedback(bid);
        await transaction.CommitAsync(ct);
        return request.CanAcceptBidsAt(clock.GetUtcNow())
            ? new(SupplierBidOutcome.Success, feedback)
            : FeedbackClosed();
    }

    private static SupplierRankingFeedbackResult FeedbackClosed() =>
        new(SupplierBidOutcome.Conflict, Error: "Ranking feedback is available only while the bidding request is open.");

    public async Task<SupplierBidResult> SubmitAsync(int supplier, long requestId, SaveSupplierBid input,
        ClaimsPrincipal principal, AuthenticatedJwtAccount account, CancellationToken ct)
    {
        if (input.OperationId == Guid.Empty) return Invalid("A non-empty operation ID is required.");
        if (input.RowVersion is not null || input.RevisionReason is not null)
            return Invalid("A new quotation cannot supply revision metadata.");

        await using var transaction = await bids.BeginWriteAsync(ct);
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { action = "offer-submit", requestId, input.Items, input.Terms }));
        var receipt = await db.BiddingOperationReceipts.FromSqlInterpolated($"SELECT * FROM dbo.BiddingOperationReceipts WITH (UPDLOCK, HOLDLOCK) WHERE OperationId = {input.OperationId}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (receipt is not null)
        {
            if (receipt.SupplierUserId != account.UserId || receipt.BiddingRequestId != requestId || receipt.Action != "offer-submit" || receipt.ResponseJson is null ||
                !CryptographicOperations.FixedTimeEquals(receipt.RequestHash, hash)) return Conflict("The operation ID was already used for another request.");
            var recovered = JsonSerializer.Deserialize<SupplierBidResponse>(receipt.ResponseJson, SnapshotJson);
            return recovered is null ? Conflict("The saved operation receipt could not be verified.") : new(SupplierBidOutcome.Success, recovered);
        }
        var request = await requests.FindForUpdateAsync(requestId, ct);
        if (request is null || request.Status == BiddingRequestStatus.Draft)
            return new(SupplierBidOutcome.Missing);
        if (!await IsCurrentAsync(supplier, principal, account, ct))
            return new(SupplierBidOutcome.Ineligible);
        if (!request.CanAcceptBidsAt(clock.GetUtcNow()))
            return Closed();
        if (await bids.BidExistsAsync(supplier, requestId, ct))
            return Conflict("A quotation already exists for this request.");

        var (items, total, error) = await ValidateQuoteAsync(supplier, request, input, ct);
        if (error is not null)
            return Invalid(error);

        var now = clock.GetUtcNow();
        if (!request.CanAcceptBidsAt(now))
            return Closed();

        var bid = new SupplierBid(requestId, supplier, now);
        ApplyQuote(bid, input, items, total, now);
        bids.Add(bid);
        await bids.SaveAsync(ct);
        await notifications.RequestEventAsync(requestId, $"quotation:{bid.Id}", "Quotation received",
            "A supplier submitted a quotation for your request.", now, ct);
        if (!request.CanAcceptBidsAt(clock.GetUtcNow()))
            return Closed();

        var response = ToResponse(bid, request, now);
        db.BiddingOperationReceipts.Add(new BiddingOperationReceipt { OperationId = input.OperationId, BuyerUserId = Guid.Empty,
            SupplierUserId = account.UserId, BiddingRequestId = requestId, RequestHash = hash, Action = "offer-submit",
            ResponseJson = JsonSerializer.Serialize(response, SnapshotJson), CompletedAtUtc = now });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(SupplierBidOutcome.Success, response);
    }

    public Task<SupplierBidResult> ReviseAsync(int supplier, long id, SaveSupplierBid input,
        ClaimsPrincipal principal, AuthenticatedJwtAccount account, CancellationToken ct) =>
        MutateAsync(supplier, id, input.OperationId, "offer-revise", SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { action = "offer-revise", id, input.RowVersion, input.Items, input.Terms, input.RevisionReason })), input.RowVersion!, principal, account, false, async (bid, request) =>
        {
            if (bid.CurrentRevisionNumber == int.MaxValue)
                return Conflict("The quotation revision limit has been reached.");

            var (items, total, error) = await ValidateQuoteAsync(supplier, request, input, ct);
            if (error is not null)
                return Invalid(error);

            // Replacing all rows avoids transient collisions on the unique request-item key.
            // The delete and the new rows are committed with the revision and bid row version.
            await bids.RemoveItemsAsync(bid.Id, ct);
            var now = clock.GetUtcNow();
            if (!request.CanAcceptBidsAt(now))
                return Closed();

            ApplyQuote(bid, input, items, total, now);
            return null;
        }, ct);

    public Task<SupplierBidResult> WithdrawAsync(int supplier, long id, WithdrawSupplierBid input,
        ClaimsPrincipal principal, AuthenticatedJwtAccount account, CancellationToken ct) =>
        MutateAsync(supplier, id, input.OperationId, "offer-withdraw", SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { action = "offer-withdraw", id, input.RowVersion, reason = input.Reason.Trim() })), input.RowVersion!, principal, account, true, (bid, request) =>
        {
            var now = clock.GetUtcNow();
            if (!request.CanAcceptBidsAt(now))
                return Task.FromResult<SupplierBidResult?>(Closed());

            bid.Withdraw(input.Reason.Trim(), now);
            return Task.FromResult<SupplierBidResult?>(null);
        }, ct);

    private async Task<SupplierBidResult> MutateAsync(int supplier, long bidId, Guid operationId, string action, byte[] requestHash, byte[] version,
        ClaimsPrincipal principal, AuthenticatedJwtAccount account, bool includeItems,
        Func<SupplierBid, BiddingRequest, Task<SupplierBidResult?>> change, CancellationToken ct)
    {
        // Resolve the parent without a write transaction so no bid lock precedes the parent lock.
        var requestId = await bids.FindOwnRequestIdAsync(supplier, bidId, ct);
        if (!requestId.HasValue)
            return new(SupplierBidOutcome.Missing);

        await using var transaction = await bids.BeginWriteAsync(ct);
        if (operationId == Guid.Empty) return Invalid("A non-empty operation ID is required.");
        var receipt = await db.BiddingOperationReceipts.FromSqlInterpolated($"SELECT * FROM dbo.BiddingOperationReceipts WITH (UPDLOCK, HOLDLOCK) WHERE OperationId = {operationId}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (receipt is not null)
        {
            if (receipt.SupplierUserId != account.UserId || receipt.BiddingRequestId != requestId.Value || receipt.Action != action || receipt.ResponseJson is null ||
                !CryptographicOperations.FixedTimeEquals(receipt.RequestHash, requestHash)) return Conflict("The operation ID was already used for another request.");
            var recovered = JsonSerializer.Deserialize<SupplierBidResponse>(receipt.ResponseJson, SnapshotJson);
            return recovered is null ? Conflict("The saved operation receipt could not be verified.") : new(SupplierBidOutcome.Success, recovered);
        }
        var request = await requests.FindForUpdateAsync(requestId.Value, ct);
        if (request is null)
            return new(SupplierBidOutcome.Missing);
        if (!await IsCurrentAsync(supplier, principal, account, ct))
            return new(SupplierBidOutcome.Ineligible);

        var bid = await bids.FindOwnBidAsync(supplier, bidId, includeItems, ct);
        if (bid is null)
            return new(SupplierBidOutcome.Missing);
        if (!bid.RowVersion.AsSpan().SequenceEqual(version))
            return Conflict("The quotation has changed. Retrieve it and retry.");
        if (bid.Status != SupplierBidStatus.Active)
            return Conflict("A withdrawn quotation is terminal.");
        if (!request.CanAcceptBidsAt(clock.GetUtcNow()))
            return Closed();

        try
        {
            var error = await change(bid, request);
            if (error is not null)
                return error;

            await bids.SaveAsync(ct);
            var observedAt = clock.GetUtcNow();
            if (!request.CanAcceptBidsAt(observedAt))
                return Closed();

            var response = ToResponse(bid, request, observedAt);
            db.BiddingOperationReceipts.Add(new BiddingOperationReceipt { OperationId = operationId, BuyerUserId = Guid.Empty,
                SupplierUserId = account.UserId, BiddingRequestId = requestId.Value, RequestHash = requestHash, Action = action,
                ResponseJson = JsonSerializer.Serialize(response, SnapshotJson), CompletedAtUtc = observedAt });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new(SupplierBidOutcome.Success, response);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The quotation has changed. Retrieve it and retry.");
        }
    }

    private async Task<(SupplierBidItem[] Items, decimal Total, string? Error)> ValidateQuoteAsync(
        int supplier, BiddingRequest request, SaveSupplierBid input, CancellationToken ct)
    {
        var requested = request.Items.ToDictionary(item => item.Id);
        if (input.Items.Length == 0 ||
            input.Items.Select(item => item.BiddingRequestItemId).Distinct().Count() != input.Items.Length ||
            input.Items.Any(item => !requested.TryGetValue(item.BiddingRequestItemId, out var requirement) ||
                item.Quantity != requirement.Quantity))
            return ([], 0, "Each quoted item must belong to this request and cover its full quantity once.");

        var categoriesInQuote = input.Items.Select(item => requested[item.BiddingRequestItemId].CategoryId).Distinct().ToHashSet();
        var eligibleCategories = (await PublicCategoriesAsync(ct)).Where(categoriesInQuote.Contains).ToArray();
        if (eligibleCategories.Length != categoriesInQuote.Count)
            return ([], 0, "A quoted category is unavailable.");

        var demand = input.Items.GroupBy(item => item.ProductId)
            .ToDictionary(group => group.Key, group => group.Sum(item => (long)item.Quantity));
        var catalogue = await bids.FindProductsAsync(supplier, eligibleCategories, demand.Keys.ToArray(), ct);
        if (input.Items.Any(item => !catalogue.TryGetValue(item.ProductId, out var product) ||
                product.CategoryId != requested[item.BiddingRequestItemId].CategoryId ||
                product.AvailableQuantity < demand[item.ProductId]))
            return ([], 0, "Every offered product must be in your eligible catalogue, match the item category, and cover aggregate demand.");

        var priced = SupplierBidPricing.Calculate(input.Items);
        return priced is { } quote ? (quote.Items, quote.Total, null)
            : ([], 0, "The quotation amount exceeds supported pricing limits or contains an invalid price.");
    }

    private async Task<bool> IsCurrentAsync(int supplier, ClaimsPrincipal principal, AuthenticatedJwtAccount account,
        CancellationToken ct) =>
        await accountState.CheckAsync(account.UserId, account.TokenVersion, ct) == JwtAccountState.Current &&
        await ResolveSupplierAsync(principal, ct) == supplier;

    private async Task<int[]> PublicCategoriesAsync(CancellationToken ct) =>
        (await categories.ListPublicAsync(ct)).Select(category => category.Id).ToArray();

    private static void ApplyQuote(SupplierBid bid, SaveSupplierBid input, SupplierBidItem[] items, decimal total, DateTimeOffset now)
    {
        var terms = input.Terms?.Trim();
        var snapshot = JsonSerializer.Serialize(new
        {
            schemaVersion = 1, totalAmount = total, terms,
            items = items.Select(item => new
            {
                item.BiddingRequestItemId, item.ProductId, item.Quantity, item.UnitPrice, item.LineTotal,
                item.WarrantyMonths, item.DeliveryDays, item.Specifications, item.Terms
            })
        }, SnapshotJson);
        bid.ReplaceQuote(total, terms, items, snapshot, input.RevisionReason?.Trim(), now);
    }

    private static SupplierBidResponse ToResponse(SupplierBid bid, BiddingRequest request, DateTimeOffset now) =>
        new(bid.Id, bid.BiddingRequestId, request.Title, request.EndAtUtc, request.StatusAt(now), bid.Status,
            bid.TotalAmount, bid.Terms, bid.CreatedAtUtc, bid.UpdatedAtUtc, bid.WithdrawnAtUtc,
            bid.WithdrawalReason, bid.CurrentRevisionNumber, bid.RowVersion,
            bid.Items.OrderBy(item => item.BiddingRequestItemId).Select(item => new SupplierBidItemResponse(item.Id,
                item.BiddingRequestItemId, item.ProductId, item.Quantity, item.UnitPrice, item.LineTotal,
                item.WarrantyMonths, item.DeliveryDays, item.Specifications, item.Terms)).ToArray());

    private static SupplierBidResult Invalid(string message) => new(SupplierBidOutcome.Invalid, Error: message);
    private static SupplierBidResult Conflict(string message) => new(SupplierBidOutcome.Conflict, Error: message);
    private static SupplierBidResult Closed() => Conflict("The bidding request is not currently open.");
}
