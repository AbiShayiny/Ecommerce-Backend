using System.Net;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
using Product = Ecommerce_Backend.Domain.Entities.Product.Product;
using static Ecommerce_Backend.Application.DTOs.Bidding.BiddingSplitBasketStatus;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class SupplierBidsIntegrationTests
{
    [Fact]
    public async Task SplitBasketChecksBuyerOwnershipWeightsAndLifecycle()
    {
        var buyer = await BuyerToken();
        var foreignBuyer = await BuyerToken();
        var supplier = await NewSupplier();
        var draft = await NewRequest(buyer);
        var open = await Publish(buyer, await NewRequest(buyer));
        var future = await Publish(buyer, await NewRequest(buyer, start: DateTimeOffset.UtcNow.AddHours(12)));
        var cancelled = await Publish(buyer, await NewRequest(buyer));
        await Cancel(buyer, cancelled, HttpStatusCode.OK);
        var path = SplitBasketPath(open.Id);
        var pathV2 = $"{Buyer}/v2/{open.Id}/split-basket-recommendation";
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, pathV2, null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, pathV2, supplier.Token);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, pathV2, foreignBuyer);

        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, path, null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, supplier.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin));
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path + "?buyerId=1", foreignBuyer);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, SplitBasketPath(long.MaxValue), buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, SplitBasketPath(0), buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, $"{Buyer}/invalid/split-basket-recommendation", buyer);
        foreach (var query in new[] { "?priceWeight=101", "?warrantyWeight=-1", "?deliveryWeight=text",
            "?priceWeight=0&warrantyWeight=0&deliveryWeight=0" })
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, path + query, buyer);
        foreach (var request in new[] { draft, open, future, cancelled })
            await Expect(HttpStatusCode.Conflict, HttpMethod.Get, SplitBasketPath(request.Id), buyer);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await CloseForAwardEligibility(db, open.Id);
        var empty = await Read<BiddingSplitBasketResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        var emptyV2 = await Read<BiddingSplitBasketV2>(HttpStatusCode.OK, HttpMethod.Get, pathV2, buyer);
        Assert.Equal(open.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), emptyV2.BiddingRequestId);
        Assert.Equal(open.Items.Select(item => item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), emptyV2.MissingEligibleRequestItemIds);
        Assert.Equal(BiddingRequestStatus.Closed, empty.EffectiveStatus);
        Assert.Equal(new BiddingRankingFactors(60m, 25m, 15m), empty.EffectiveWeights);
        Assert.Equal(0, empty.EligibleCandidateCount);
        Assert.Null(empty.LowestCostRecommendation);
        Assert.Null(empty.BestValueRecommendation);
        Assert.Null(empty.SingleSupplierRecommendation);
        Assert.Null(empty.MultiSupplierRecommendation);
        Assert.Equal("No active quotations.", empty.Explanation);
        Assert.Equal(open.Items.Select(item => item.Id), empty.MissingEligibleRequestItemIds);

        foreach (var status in new[] { BiddingRequestStatus.Awarded, BiddingRequestStatus.Expired })
        {
            await db.BiddingRequests.Where(row => row.Id == open.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.Status, status));
            await Expect(HttpStatusCode.Conflict, HttpMethod.Get, path, buyer);
        }
        await Expire(open.Id);
        await db.BiddingRequests.Where(row => row.Id == open.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Status, BiddingRequestStatus.Closed));
        await Expect(HttpStatusCode.Conflict, HttpMethod.Get, path, buyer);
    }

    [Fact]
    public async Task SplitBasketOptimizesCurrentPartialAndCompleteQuotesWithoutWriting()
    {
        var buyer = await BuyerToken();
        var shared = await NewSupplier();
        var single = await NewSupplier();
        var partialFirst = await NewSupplier();
        var partialSecond = await NewSupplier();
        var withdrawn = await NewSupplier();
        var category = fixture.RegistrationCategoryId;
        var sharedProduct = await AddProduct(shared.Id, category, 4);
        var singleProduct = await AddProduct(single.Id, category, 4);
        var firstProduct = await AddProduct(partialFirst.Id, category, 2);
        var secondProduct = await AddProduct(partialSecond.Id, category, 2);
        var withdrawnProduct = await AddProduct(withdrawn.Id, category, 4);
        var request = await Publish(buyer, await NewRequest(buyer, [Requirement(category), Requirement(category)]));
        var first = request.Items[0];
        var second = request.Items[1];
        var sharedBid = await Submit(shared.Token, request, [Offer(first, sharedProduct, 2.50m), Offer(second, sharedProduct, 2.50m)]);
        var singleBid = await Submit(single.Token, request, [Offer(first, singleProduct, 4.50m), Offer(second, singleProduct, 4.50m)]);
        var original = await Submit(partialFirst.Token, request, [Offer(first, firstProduct, 8m, 36)]);
        var revised = await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Put, $"{Bids}/{original.Id}", partialFirst.Token,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), RowVersion = original.RowVersion, Items = [Offer(first, firstProduct, 3.50m, 36)] });
        var secondBid = await Submit(partialSecond.Token, request, [Offer(second, secondProduct, 4m, 36)]);
        var removed = await Submit(withdrawn.Token, request, [Offer(first, withdrawnProduct, 1m), Offer(second, withdrawnProduct, 1m)]);
        await Expect(HttpStatusCode.OK, HttpMethod.Post, $"{Bids}/{removed.Id}/withdraw", withdrawn.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = removed.RowVersion, Reason = "Unavailable" });

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(row => row.Id == sharedProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 3));
        await db.Set<Product>().Where(row => row.Id == firstProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Price, 999m));
        await CloseForAwardEligibility(db, request.Id);
        var before = await Snapshot();
        var path = SplitBasketPath(request.Id);
        var response = await Read<BiddingSplitBasketResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(6, response.EligibleCandidateCount);
        Assert.Empty(response.MissingEligibleRequestItemIds);
        Assert.True(response.Search.Complete);
        Assert.Equal("weighted-quotation-v1", response.ScoringAlgorithm);

        var lowest = response.LowestCostRecommendation!;
        Assert.True(lowest.CompleteBasket);
        Assert.True(lowest.OptimalityProven);
        Assert.Equal(new[] { first.Id, second.Id }, lowest.SelectedAllocations.Select(line => line.BiddingRequestItemId));
        Assert.All(lowest.SelectedAllocations, line => Assert.Equal(2, line.Quantity));
        Assert.Equal(new[] { revised.Id, sharedBid.Id }, lowest.SelectedAllocations.Select(line => line.SupplierBidId));
        Assert.Equal(12m, lowest.NegotiatedTotal);
        Assert.Equal(6m, lowest.SavingsAmount);
        Assert.Equal(33.33m, lowest.SavingsPercentage);
        Assert.Equal(revised.RowVersion, lowest.SelectedAllocations[0].QuotationRowVersion);
        Assert.Equal(2, lowest.SelectedAllocations[0].LatestRevisionNumber);
        Assert.Equal(3.50m, lowest.SelectedAllocations[0].NegotiatedUnitPrice);
        Assert.Equal(2, response.MultiSupplierRecommendation!.SupplierGroups.Count);
        Assert.Equal(12m, response.MultiSupplierRecommendation.NegotiatedTotal);
        Assert.Equal(18m, response.SingleSupplierRecommendation!.NegotiatedTotal);
        Assert.All(response.SingleSupplierRecommendation.SelectedAllocations, line => Assert.Equal(singleBid.Id, line.SupplierBidId));
        Assert.Equal(15m, response.BestValueRecommendation!.NegotiatedTotal);
        Assert.Equal(new[] { revised.Id, secondBid.Id }, response.BestValueRecommendation.SelectedAllocations.Select(line => line.SupplierBidId));

        var priceOnly = await Read<BiddingSplitBasketResponse>(HttpStatusCode.OK, HttpMethod.Get,
            path + "?priceWeight=2&warrantyWeight=0&deliveryWeight=0", buyer);
        Assert.Equal(new BiddingRankingFactors(100m, 0m, 0m), priceOnly.EffectiveWeights);
        Assert.Equal(12m, priceOnly.BestValueRecommendation!.NegotiatedTotal);
        Assert.Equal(lowest.NegotiatedTotal, priceOnly.LowestCostRecommendation!.NegotiatedTotal);
        using var raw = await Send(HttpMethod.Get, path, buyer);
        var body = await raw.Content.ReadAsStringAsync();
        foreach (var privateField in new[] { "stockQuantity", "availableStock", "applicationUserId", "ownerContactName", "ownerNicNumber", "snapshot" })
            Assert.DoesNotContain(privateField, body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, await Snapshot());

        async Task<string> Snapshot()
        {
            var stock = await db.Set<Product>().OrderBy(row => row.Id).Select(row => new { row.Id, row.StockQuantity }).ToArrayAsync();
            var bids = await db.SupplierBids.Where(row => row.BiddingRequestId == request.Id).OrderBy(row => row.Id)
                .Select(row => new { row.Status, row.RowVersion, row.CurrentRevisionNumber }).ToArrayAsync();
            var parent = await db.BiddingRequests.Where(row => row.Id == request.Id)
                .Select(row => new { row.Status, row.RowVersion }).SingleAsync();
            return JsonSerializer.Serialize(new { stock, bids, parent, Orders = await db.Orders.CountAsync(),
                Payments = await db.Payments.CountAsync() });
        }
    }

    [Fact]
    public async Task SplitBasketDistinguishesStockInfeasibilityMissingCoverageAndNoEligibleLines()
    {
        var buyer = await BuyerToken();
        var shared = await NewSupplier();
        var inactive = await NewSupplier();
        var hidden = await NewSupplier();
        var unapproved = await NewSupplier();
        var category = fixture.RegistrationCategoryId;
        var request = await Publish(buyer, await NewRequest(buyer, [Requirement(category), Requirement(category)]));
        var first = request.Items[0];
        var second = request.Items[1];
        var repeatedProduct = await AddProduct(shared.Id, category, 4);
        var inactiveProduct = await AddProduct(inactive.Id, category, 2);
        var hiddenProduct = await AddProduct(hidden.Id, category, 2);
        var unapprovedProduct = await AddProduct(unapproved.Id, category, 2);
        var outOfStockProduct = await AddProduct(shared.Id, category, 2);
        await Submit(shared.Token, request, [Offer(first, repeatedProduct, 2.50m), Offer(second, repeatedProduct, 2.50m)]);
        await Submit(inactive.Token, request, [Offer(first, inactiveProduct, 1m)]);
        await Submit(hidden.Token, request, [Offer(second, hiddenProduct, 1m)]);
        await Submit(unapproved.Token, request, [Offer(second, unapprovedProduct, 1m)]);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var account = await db.Suppliers.Where(row => row.Id == inactive.Id).Select(row => row.ApplicationUserId).SingleAsync();
        await db.Users.Where(row => row.Id == account).ExecuteUpdateAsync(update => update.SetProperty(row => row.IsActive, false));
        await db.Set<Product>().Where(row => row.Id == hiddenProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Status, ProductStatus.Deactivated));
        await db.Suppliers.Where(row => row.Id == unapproved.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ApprovalStatus, SupplierApprovalStatus.Pending));
        await db.Set<Product>().Where(row => row.Id == repeatedProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 2));
        await db.Set<Product>().Where(row => row.Id == outOfStockProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 1));
        await CloseForAwardEligibility(db, request.Id);

        var path = SplitBasketPath(request.Id);
        var infeasible = await Read<BiddingSplitBasketResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(2, infeasible.EligibleCandidateCount);
        Assert.Empty(infeasible.MissingEligibleRequestItemIds);
        Assert.Null(infeasible.LowestCostRecommendation);
        Assert.Equal(Infeasible, infeasible.Search.LowestCostStatus);
        Assert.Contains("aggregate inventory", infeasible.Explanation);

        await db.SupplierBidItems.Where(row => row.BiddingRequestItemId == second.Id && row.ProductId == repeatedProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ProductId, outOfStockProduct));
        var missing = await Read<BiddingSplitBasketResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(1, missing.EligibleCandidateCount);
        Assert.Equal(second.Id, Assert.Single(missing.MissingEligibleRequestItemIds));
        Assert.Null(missing.BestValueRecommendation);

        await db.Set<Product>().Where(row => row.Id == repeatedProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 1));
        var none = await Read<BiddingSplitBasketResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(0, none.EligibleCandidateCount);
        Assert.Equal("No eligible quotation lines.", none.Explanation);
        Assert.Equal(2, none.MissingEligibleRequestItemIds.Count);
    }

    [Fact]
    public void SplitBasketHasOpenApiMetadata()
    {
        using var scope = fixture.Services.CreateScope();
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = document.Paths[Buyer + "/{id}/split-basket-recommendation"].Operations![HttpMethod.Get];
        Assert.Equal(new[] { "200", "400", "401", "403", "404", "409" }, operation.Responses!.Keys.Order());
        Assert.Equal(new[] { "deliveryweight", "id", "priceweight", "warrantyweight" },
            operation.Parameters!.Select(parameter => parameter.Name!.ToLowerInvariant()).Order(StringComparer.Ordinal));
    }

    private static string SplitBasketPath(long id) => $"{Buyer}/{id}/split-basket-recommendation";

    private static SupplierBidItemInput Offer(BiddingRequestItemResponse item, int product, decimal price, int warranty = 0) =>
        QuoteItem(item, product) with { UnitPrice = price, WarrantyMonths = warranty };
}
