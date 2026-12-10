using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
using Category = Ecommerce_Backend.Domain.Entities.Category.Category;
using Product = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class SupplierBidsIntegrationTests(SupplierIntegrationFixture integrationFixture) : IClassFixture<SupplierIntegrationFixture>
{
    private readonly SupplierIntegrationFixture fixture = integrationFixture;
    private const string Buyer = "/api/buyer/bidding/requests";
    private const string Requests = "/api/supplier/bidding/requests";
    private const string Bids = "/api/supplier/bidding/bids";

    [Fact]
    public async Task VersionTwoSupplierReadsPreserveOfferAndRequestIdsAsDecimalStrings()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var product = await AddProduct(supplier.Id, fixture.RegistrationCategoryId, 10);
        var request = await Publish(buyer, await NewRequest(buyer));
        var offer = await Submit(supplier.Token, request, [QuoteItem(request.Items[0], product)]);

        var page = await Read<SupplierBiddingPage<SupplierRequestSummaryV2>>(HttpStatusCode.OK, HttpMethod.Get,
            Requests + "/v2", supplier.Token);
        Assert.Contains(page.Items, item => item.Id == request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var detail = await Read<SupplierRequestDetailV2>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Requests}/v2/{request.Id}", supplier.Token);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), detail.Request.Id);
        Assert.Equal(request.Items[0].Id.ToString(System.Globalization.CultureInfo.InvariantCulture), Assert.Single(detail.Items).Id);
        Assert.Equal(offer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), detail.OwnBid?.Id);
        Assert.Equal(offer.Items[0].Id.ToString(System.Globalization.CultureInfo.InvariantCulture), detail.OwnBid?.Items[0].Id);

        var own = await Read<SupplierBiddingPage<SupplierBidResponseV2>>(HttpStatusCode.OK, HttpMethod.Get,
            Bids + "/v2", supplier.Token);
        Assert.Equal(offer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), Assert.Single(own.Items).Id);
        var ownDetail = await Read<SupplierBidResponseV2>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Bids}/v2/{offer.Id}", supplier.Token);
        Assert.Equal(offer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), ownDetail.Id);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), ownDetail.BiddingRequestId);
        Assert.Equal(offer.Items[0].BiddingRequestItemId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Assert.Single(ownDetail.Items).BiddingRequestItemId);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Bids}/v2/{offer.Id}", (await NewSupplier()).Token);
    }

    [Fact]
    public async Task VersionTwoOfferMutationsPreserveExactIdsOwnershipAndExpectedVersions()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var other = await NewSupplier();
        var product = await AddProduct(supplier.Id, fixture.RegistrationCategoryId, 10);
        var request = await Publish(buyer, await NewRequest(buyer));
        var requestId = request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var requirementId = request.Items[0].Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var input = new SaveSupplierBidV2
        { OperationId = Guid.NewGuid(),
            Terms = "Synthetic terms",
            Items = [new SupplierBidItemInputV2 { BiddingRequestItemId = requirementId, ProductId = product,
                Quantity = request.Items[0].Quantity, UnitPrice = 20.50m, WarrantyMonths = 12, DeliveryDays = 4,
                Specifications = "Synthetic item", Terms = "Synthetic line" }]
        };
        var created = await Read<SupplierBidResponseV2>(HttpStatusCode.Created, HttpMethod.Post,
            $"{Requests}/v2/{requestId}/bids", supplier.Token, input);
        var recoveredSubmission = await Read<SupplierBidResponseV2>(HttpStatusCode.Created, HttpMethod.Post,
            $"{Requests}/v2/{requestId}/bids", supplier.Token, input);
        Assert.Equal(created.Id, recoveredSubmission.Id);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Requests}/v2/{requestId}/bids", supplier.Token,
            input with { Terms = "Changed payload" });
        Assert.Equal(requestId, created.BiddingRequestId);
        Assert.Equal(requirementId, Assert.Single(created.Items).BiddingRequestItemId);
        await BiddingReceiptAssertions.Verify(fixture, input.OperationId, request.Id, "offer-submit", supplier.Token);
        var bidId = created.Id;
        var revisePath = $"{Bids}/v2/{bidId}";
        var revise = input with { OperationId = Guid.NewGuid(), RowVersion = created.RowVersion, RevisionReason = "Synthetic revision",
            Items = [input.Items[0] with { UnitPrice = 22.25m }] };
        await Expect(HttpStatusCode.NotFound, HttpMethod.Put, revisePath, other.Token, revise);
        var revised = await Read<SupplierBidResponseV2>(HttpStatusCode.OK, HttpMethod.Put, revisePath, supplier.Token, revise);
        await BiddingReceiptAssertions.Verify(fixture, revise.OperationId, request.Id, "offer-revise", supplier.Token);
        Assert.Equal(bidId, revised.Id);
        Assert.Equal(requestId, revised.BiddingRequestId);
        Assert.Equal(44.50m, revised.TotalAmount);
        var recoveredRevision = await Read<SupplierBidResponseV2>(HttpStatusCode.OK, HttpMethod.Put, revisePath, supplier.Token, revise);
        Assert.Equal(revised.Id, recoveredRevision.Id);

        var withdrawPath = $"{Bids}/v2/{bidId}/withdraw";
        var withdraw = new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = revised.RowVersion, Reason = "Synthetic withdrawal" };
        await Expect(HttpStatusCode.NotFound, HttpMethod.Post, withdrawPath, other.Token, withdraw);
        var withdrawn = await Read<SupplierBidResponseV2>(HttpStatusCode.OK, HttpMethod.Post, withdrawPath, supplier.Token, withdraw);
        await BiddingReceiptAssertions.Verify(fixture, withdraw.OperationId, request.Id, "offer-withdraw", supplier.Token);
        Assert.Equal(bidId, withdrawn.Id);
        Assert.Equal("Withdrawn", withdrawn.Status.ToString());
        var recoveredWithdrawal = await Read<SupplierBidResponseV2>(HttpStatusCode.OK, HttpMethod.Post, withdrawPath, supplier.Token, withdraw);
        Assert.Equal(withdrawn.Id, recoveredWithdrawal.Id);
    }

    [Fact]
    public async Task ComparisonRequiresOwnershipAndOnlyAllowsEffectivelyOpenOrClosedRequests()
    {
        var owner = await BuyerToken();
        var other = await BuyerToken();
        var supplier = await NewSupplier();
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var draft = await NewRequest(owner);
        var scheduled = await Publish(owner, await NewRequest(owner, start: DateTimeOffset.UtcNow.AddDays(2)));
        var cancelled = await Publish(owner, await NewRequest(owner));
        await Cancel(owner, cancelled, HttpStatusCode.OK);
        var open = await Publish(owner, await NewRequest(owner));
        var path = $"{Buyer}/{open.Id}/comparison";
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, path, null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, supplier.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, admin);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path + "?buyerId=1", other);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Buyer}/{long.MaxValue}/comparison", owner);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, $"{Buyer}/0/comparison", owner);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, path + "?pageSize=51", owner);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, path + "?page=2147483647", owner);
        foreach (var unavailable in new[] { draft, scheduled, cancelled })
            await Expect(HttpStatusCode.Conflict, HttpMethod.Get, $"{Buyer}/{unavailable.Id}/comparison", owner);

        var empty = await Read<BiddingComparisonResponse>(HttpStatusCode.OK, HttpMethod.Get, path, owner);
        Assert.Equal(BiddingRequestStatus.Open, empty.Request.Status);
        Assert.Equal(open.Id, empty.Request.Id);
        Assert.Equal(0, empty.Request.TotalActiveQuotationCount);
        Assert.Empty(empty.Quotations);
    }

    [Fact]
    public async Task ComparisonUsesCurrentActiveQuotesAndNegotiatedPricesWithoutWritingData()
    {
        var owner = await BuyerToken();
        var partialSupplier = await NewSupplier();
        var completeSupplier = await NewSupplier();
        var withdrawnSupplier = await NewSupplier();
        var category = fixture.RegistrationCategoryId;
        var partialProduct = await AddProduct(partialSupplier.Id, category, 15);
        var completeProduct = await AddProduct(completeSupplier.Id, category, 15);
        var withdrawnProduct = await AddProduct(withdrawnSupplier.Id, category, 15);
        var request = await Publish(owner, await NewRequest(owner, [Requirement(category), Requirement(category)]));
        var first = request.Items[0];
        var second = request.Items[1];
        var partial = await Submit(partialSupplier.Token, request, [QuoteItem(first, partialProduct)]);
        var revised = await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Put, $"{Bids}/{partial.Id}",
            partialSupplier.Token, new SaveSupplierBid
            { OperationId = Guid.NewGuid(),
                RowVersion = partial.RowVersion, Terms = "Revised terms",
                Items = [QuoteItem(second, partialProduct) with { UnitPrice = 30.75m, WarrantyMonths = 24, DeliveryDays = 7 }]
            });
        var complete = await Submit(completeSupplier.Token, request,
            [QuoteItem(first, completeProduct), QuoteItem(second, completeProduct)]);
        var withdrawn = await Submit(withdrawnSupplier.Token, request, [QuoteItem(first, withdrawnProduct)]);
        await Expect(HttpStatusCode.OK, HttpMethod.Post, $"{Bids}/{withdrawn.Id}/withdraw", withdrawnSupplier.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = withdrawn.RowVersion, Reason = "No capacity" });

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(product => product.Id == partialProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(product => product.Price, 1234m));
        await Expire(request.Id);

        var before = await SnapshotAsync();
        var path = $"{Buyer}/{request.Id}/comparison";
        using var raw = await Send(HttpMethod.Get, path, owner);
        Assert.Equal(HttpStatusCode.OK, raw.StatusCode);
        var json = await raw.Content.ReadFromJsonAsync<JsonElement>();
        var all = json.Deserialize<BiddingComparisonResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(BiddingRequestStatus.Closed, all.Request.Status);
        Assert.Equal(2, all.Request.TotalRequestedItemCount);
        Assert.Equal(2, all.Request.TotalActiveQuotationCount);
        Assert.Equal(request.Items.Select(item => item.Id), all.RequestItems.Select(item => item.Id));
        Assert.Equal(new[] { partial.Id, complete.Id }, all.Quotations.Select(quote => quote.Id));
        var offer = all.Quotations[0];
        Assert.Equal(partialSupplier.Id, offer.SupplierId);
        Assert.StartsWith("Synthetic Business", offer.SupplierBusinessName);
        Assert.Equal(2, offer.RevisionNumber);
        Assert.Equal("Revised terms", offer.Terms);
        Assert.Equal(revised.CreatedAtUtc, offer.SubmittedAtUtc);
        Assert.Equal(revised.UpdatedAtUtc, offer.RevisedAtUtc);
        Assert.Equal(61.50m, offer.TotalAmount);
        Assert.Equal(1, offer.CoveredItemCount);
        Assert.Equal(50m, offer.BasketCoveragePercentage);
        Assert.False(offer.CoversCompleteBasket);
        var v2Comparison = await Read<BiddingComparisonResponseV2>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Buyer}/v2/{request.Id}/comparison", owner);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), v2Comparison.Request.Id);
        Assert.Equal(request.Items.Select(item => item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            v2Comparison.RequestItems.Select(item => item.Id));
        Assert.Equal(new[] { partial.Id, complete.Id }.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            v2Comparison.Quotations.Select(quote => quote.Id));
        Assert.All(v2Comparison.Quotations.SelectMany(quote => quote.Items), line =>
            Assert.Contains(line.BiddingRequestItemId, request.Items.Select(item => item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        Assert.Equal(first.Id, Assert.Single(offer.UncoveredRequestItemIds));
        var quoted = Assert.Single(offer.Items);
        Assert.Equal(second.Id, quoted.BiddingRequestItemId);
        Assert.Equal(partialProduct, quoted.ProductId);
        Assert.Equal("Catalogue keyboard", quoted.ProductName);
        Assert.Equal(30.75m, quoted.UnitPrice);
        Assert.Equal(61.50m, quoted.LineTotal);
        Assert.Equal(24, quoted.WarrantyMonths);
        Assert.Equal(7, quoted.DeliveryDays);
        Assert.True(all.Quotations[1].CoversCompleteBasket);
        Assert.Equal(100m, all.Quotations[1].BasketCoveragePercentage);
        Assert.Empty(all.Quotations[1].UncoveredRequestItemIds);
        Assert.Equal(new[]
        {
            "basketCoveragePercentage", "coveredItemCount", "coversCompleteBasket", "id", "items", "revisedAtUtc",
            "revisionNumber", "submittedAtUtc", "supplierBusinessName", "supplierId", "terms", "totalAmount",
            "uncoveredRequestItemIds"
        }.Order(), json.GetProperty("quotations")[0].EnumerateObject().Select(property => property.Name).Order());
        foreach (var page in new[] { 1, 2, 3 })
        {
            var result = await Read<BiddingComparisonResponse>(HttpStatusCode.OK, HttpMethod.Get,
                path + $"?page={page}&pageSize=1", owner);
            Assert.Equal(2, result.Request.TotalActiveQuotationCount);
            Assert.Equal(page, result.Page);
            if (page == 3)
                Assert.Empty(result.Quotations);
            else
                Assert.Equal(all.Quotations[page - 1].Id, Assert.Single(result.Quotations).Id);
        }
        Assert.Equal(before, await SnapshotAsync());

        async Task<string> SnapshotAsync()
        {
            var parent = await db.BiddingRequests.AsNoTracking().Where(row => row.Id == request.Id)
                .Select(row => new { row.RowVersion, row.Status, row.UpdatedAtUtc }).SingleAsync();
            var bids = await db.SupplierBids.AsNoTracking().Where(row => row.BiddingRequestId == request.Id)
                .OrderBy(row => row.Id).Select(row => new
                {
                    row.Id, row.RowVersion, row.TotalAmount, row.Status, row.CurrentRevisionNumber,
                    Items = row.Items.OrderBy(item => item.Id).Select(item => new { item.Id, item.UnitPrice, item.Quantity }).ToArray(),
                    Revisions = row.Revisions.OrderBy(item => item.Id).Select(item => new { item.Id, item.Snapshot }).ToArray()
                }).ToArrayAsync();
            var products = await db.Set<Product>().Where(row => new[] { partialProduct, completeProduct, withdrawnProduct }.Contains(row.Id))
                .OrderBy(row => row.Id).Select(row => new { row.Id, row.Price, row.StockQuantity }).ToArrayAsync();
            return JsonSerializer.Serialize(new { parent, bids, products });
        }
    }

    [Fact]
    public void OpenApiDocumentsBuyerComparison()
    {
        using var scope = fixture.Services.CreateScope();
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = document.Paths[Buyer + "/{id}/comparison"].Operations![HttpMethod.Get];
        Assert.Equal(new[] { "200", "400", "401", "403", "404", "409" }, operation.Responses!.Keys.Order());
        Assert.Equal(new[] { "id", "Page", "PageSize" }.Order(StringComparer.OrdinalIgnoreCase),
            operation.Parameters!.Select(parameter => parameter.Name!).Order(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RankingRestrictsAccessValidatesWeightsAndSupportsAnEmptyOpenRequest()
    {
        var owner = await BuyerToken();
        var other = await BuyerToken();
        var supplier = await NewSupplier();
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var draft = await NewRequest(owner);
        var scheduled = await Publish(owner, await NewRequest(owner, start: DateTimeOffset.UtcNow.AddDays(2)));
        var cancelled = await Publish(owner, await NewRequest(owner));
        await Cancel(owner, cancelled, HttpStatusCode.OK);
        var open = await Publish(owner, await NewRequest(owner));
        var path = $"{Buyer}/{open.Id}/ranking";

        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, path, null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, supplier.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, admin);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path + "?buyerId=1", other);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Buyer}/{long.MaxValue}/ranking", owner);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, $"{Buyer}/0/ranking", owner);
        foreach (var query in new[] { "priceWeight=-1", "warrantyWeight=100.01", "deliveryWeight=-0.1",
            "priceWeight=0&warrantyWeight=0&deliveryWeight=0", "resultLimit=51", "resultLimit=0" })
        {
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, path + "?" + query, owner);
        }

        foreach (var unavailable in new[] { draft, scheduled, cancelled })
            await Expect(HttpStatusCode.Conflict, HttpMethod.Get, $"{Buyer}/{unavailable.Id}/ranking", owner);

        var empty = await Read<BiddingRankingResponse>(HttpStatusCode.OK, HttpMethod.Get, path, owner);
        var v2Path = $"{Buyer}/v2/{open.Id}/ranking";
        var emptyV2 = await Read<BiddingRankingResponseV2>(HttpStatusCode.OK, HttpMethod.Get, v2Path, owner);
        Assert.Equal(open.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), emptyV2.BiddingRequestId);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, v2Path, other);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, v2Path, supplier.Token);
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, v2Path, null);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, v2Path + "?resultLimit=51", owner);
        Assert.Equal(open.Id, empty.BiddingRequestId);
        Assert.Equal(BiddingRequestStatus.Open, empty.Status);
        Assert.Equal(new BiddingRankingFactors(60, 25, 15), empty.EffectiveWeights);
        Assert.Equal(0, empty.TotalActiveQuotationCount);
        Assert.Empty(empty.ItemRankings);
        Assert.Empty(empty.CompleteBasketRankings);
    }

    [Fact]
    public async Task RankingUsesLatestNegotiatedOffersAndGlobalBaselinesWithoutChangingData()
    {
        var owner = await BuyerToken();
        var a = await NewSupplier();
        var b = await NewSupplier();
        var partial = await NewSupplier();
        var withdrawn = await NewSupplier();
        var category = fixture.RegistrationCategoryId;
        var aProduct = await AddProduct(a.Id, category, 15);
        var bProduct = await AddProduct(b.Id, category, 15);
        var partialProduct = await AddProduct(partial.Id, category, 15);
        var withdrawnProduct = await AddProduct(withdrawn.Id, category, 15);
        var request = await Publish(owner, await NewRequest(owner, [Requirement(category), Requirement(category)]));
        var first = request.Items[0];
        var second = request.Items[1];

        var aBid = await Submit(a.Token, request,
            [QuoteItem(first, aProduct) with { UnitPrice = 25 }, QuoteItem(second, aProduct) with { UnitPrice = 20 }]);
        await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Put, $"{Bids}/{aBid.Id}", a.Token,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), RowVersion = aBid.RowVersion, Terms = "Private diagnostic marker",
                Items = [QuoteItem(first, aProduct) with { UnitPrice = 20 }, QuoteItem(second, aProduct) with { UnitPrice = 20 }] });
        var bBid = await Submit(b.Token, request,
            [QuoteItem(first, bProduct) with { UnitPrice = 40, WarrantyMonths = 24, DeliveryDays = 2 },
             QuoteItem(second, bProduct) with { UnitPrice = 40, WarrantyMonths = 24, DeliveryDays = 2 }]);
        var partialBid = await Submit(partial.Token, request,
            [QuoteItem(second, partialProduct) with { UnitPrice = 10, WarrantyMonths = 0, DeliveryDays = 1 }]);
        var withdrawnBid = await Submit(withdrawn.Token, request,
            [QuoteItem(first, withdrawnProduct) with { UnitPrice = 1, WarrantyMonths = 120, DeliveryDays = 1 }]);
        await Expect(HttpStatusCode.OK, HttpMethod.Post, $"{Bids}/{withdrawnBid.Id}/withdraw", withdrawn.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = withdrawnBid.RowVersion, Reason = "No capacity" });

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(product => product.Id == aProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(product => product.Price, 1234m));
        await Expire(request.Id);

        var before = await Snapshot();
        var path = $"{Buyer}/{request.Id}/ranking";
        using var response = await Send(HttpMethod.Get, path, owner);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var ranking = json.Deserialize<BiddingRankingResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var rankingV2 = await Read<BiddingRankingResponseV2>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Buyer}/v2/{request.Id}/ranking", owner);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), rankingV2.BiddingRequestId);
        Assert.Equal(first.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), rankingV2.ItemRankings[0].BiddingRequestItemId);
        Assert.Equal(aBid.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), rankingV2.ItemRankings[0].Offers[0].SupplierBidId);
        Assert.Equal(BiddingRequestStatus.Closed, ranking.Status);
        Assert.Equal("weighted-quotation-v1", ranking.Algorithm);
        Assert.Equal(3, ranking.TotalActiveQuotationCount);
        Assert.Equal(new[] { first.Id, second.Id }, ranking.ItemRankings.Select(item => item.BiddingRequestItemId));
        Assert.Equal(new[] { aBid.Id, bBid.Id }, ranking.ItemRankings[0].Offers.Select(offer => offer.SupplierBidId));
        var best = ranking.ItemRankings[0].Offers[0];
        Assert.Equal(2, best.RevisionNumber);
        Assert.Equal(aProduct, best.OfferedProductId);
        Assert.Equal("Catalogue keyboard", best.OfferedProductName);
        Assert.StartsWith("Synthetic Business", best.SupplierBusinessName);
        Assert.Equal(20m, best.NegotiatedUnitPrice);
        Assert.Equal(40m, best.NegotiatedTotal);
        Assert.Equal(new BiddingRankingFactors(100, 50, 50), best.CriterionScores);
        Assert.Equal(80m, best.WeightedScore);
        Assert.Equal(70m, ranking.ItemRankings[0].Offers[1].WeightedScore);

        var secondBest = ranking.ItemRankings[1].Offers[0];
        Assert.Equal(partialBid.Id, secondBest.SupplierBidId);
        Assert.Equal(50m, secondBest.BasketCoveragePercentage);
        Assert.Equal(75m, secondBest.WeightedScore);
        Assert.Equal(2, ranking.CompleteBasketQuotationCount);
        Assert.Equal(new[] { aBid.Id, bBid.Id }, ranking.CompleteBasketRankings.Select(offer => offer.SupplierBidId));
        Assert.Equal(80m, ranking.CompleteBasketRankings[0].NegotiatedTotal);
        Assert.Equal(80m, ranking.CompleteBasketRankings[0].WeightedScore);

        var custom = await Read<BiddingRankingResponse>(HttpStatusCode.OK, HttpMethod.Get,
            path + "?priceWeight=0&warrantyWeight=10&deliveryWeight=0", owner);
        Assert.Equal(new BiddingRankingFactors(0, 100, 0), custom.EffectiveWeights);
        Assert.Equal(bBid.Id, custom.CompleteBasketRankings[0].SupplierBidId);
        var limited = await Read<BiddingRankingResponse>(HttpStatusCode.OK, HttpMethod.Get, path + "?resultLimit=1", owner);
        Assert.Equal(best, Assert.Single(limited.ItemRankings[0].Offers));
        Assert.Equal(secondBest, Assert.Single(limited.ItemRankings[1].Offers));
        Assert.Equal(ranking.CompleteBasketRankings[0], Assert.Single(limited.CompleteBasketRankings));
        Assert.Equal(3, limited.ItemRankings[1].EligibleOfferCount);
        Assert.Equal(new[]
        {
            "basketCoveragePercentage", "criterionScores", "deliveryDays", "negotiatedTotal", "negotiatedUnitPrice",
            "offeredProductId", "offeredProductName", "rank", "revisionNumber", "supplierBidId",
            "supplierBusinessName", "warrantyMonths", "weightedScore"
        }.Order(), json.GetProperty("itemRankings")[0].GetProperty("offers")[0].EnumerateObject()
            .Select(property => property.Name).Order());
        Assert.DoesNotContain("Private diagnostic marker", json.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Private destination", json.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(before, await Snapshot());

        async Task<string> Snapshot()
        {
            var parent = await db.BiddingRequests.AsNoTracking().Where(row => row.Id == request.Id)
                .Select(row => new { row.RowVersion, row.Status, row.UpdatedAtUtc }).SingleAsync();
            var bids = await db.SupplierBids.AsNoTracking().Where(row => row.BiddingRequestId == request.Id)
                .OrderBy(row => row.Id).Select(row => new
                {
                    row.Id, row.RowVersion, row.Status, row.CurrentRevisionNumber, row.TotalAmount,
                    Items = row.Items.OrderBy(item => item.Id).Select(item => new { item.Id, item.UnitPrice, item.Quantity }).ToArray(),
                    Revisions = row.Revisions.OrderBy(item => item.Id).Select(item => item.Snapshot).ToArray()
                }).ToArrayAsync();
            var products = await db.Set<Product>().Where(row => new[] { aProduct, bProduct, partialProduct, withdrawnProduct }.Contains(row.Id))
                .OrderBy(row => row.Id).Select(row => new { row.Id, row.Price, row.StockQuantity }).ToArrayAsync();
            return JsonSerializer.Serialize(new { parent, bids, products, Orders = await db.Orders.CountAsync() });
        }
    }

    [Fact]
    public void OpenApiDocumentsBuyerRanking()
    {
        using var scope = fixture.Services.CreateScope();
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = document.Paths[Buyer + "/{id}/ranking"].Operations![HttpMethod.Get];
        Assert.Equal(new[] { "200", "400", "401", "403", "404", "409" }, operation.Responses!.Keys.Order());
        Assert.Equal(new[] { "id", "priceWeight", "warrantyWeight", "deliveryWeight", "resultLimit" }
                .Order(StringComparer.OrdinalIgnoreCase),
            operation.Parameters!.Select(parameter => parameter.Name!).Order(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RankingFeedbackEnforcesOwnershipEligibilityAndLiveLifecycle()
    {
        var buyer = await BuyerToken();
        var owner = await NewSupplier();
        var other = await NewSupplier();
        var pending = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var pendingToken = fixture.IssueToken(pending.UserId, UserRoles.Supplier);
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var product = await AddProduct(owner.Id, fixture.RegistrationCategoryId, 15);
        var request = await Publish(buyer, await NewRequest(buyer));
        var bid = await Submit(owner.Token, request, [QuoteItem(request.Items[0], product)]);
        var path = $"{Bids}/{bid.Id}/ranking-feedback";

        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, path, null);
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, path, pendingToken);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, buyer);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, admin);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path, other.Token);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Bids}/{long.MaxValue}/ranking-feedback", owner.Token);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, path + "?priceWeight=100", owner.Token);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, path + "?supplierId=1", owner.Token);

        var own = await Read<SupplierRankingFeedbackResponse>(HttpStatusCode.OK, HttpMethod.Get, path, owner.Token);
        var v2Path = $"{Bids}/v2/{bid.Id}/ranking-feedback";
        var v2 = await Read<SupplierRankingFeedbackResponseV2>(HttpStatusCode.OK, HttpMethod.Get, v2Path, owner.Token);
        Assert.Equal(bid.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), v2.SupplierBidId);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), v2.BiddingRequestId);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, v2Path, other.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, v2Path, buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, v2Path + "?priceWeight=100", owner.Token);
        Assert.Equal(BiddingRequestStatus.Open, own.RequestStatus);
        Assert.Equal(SupplierBidStatus.Active, own.QuotationStatus);
        Assert.Equal(bid.Id, own.SupplierBidId);
        Assert.Equal(bid.TotalAmount, own.OwnQuotationTotal);
        Assert.False(own.FeedbackAvailable);
        Assert.Null(Assert.Single(own.ItemFeedback).Feedback.Performance);
        Assert.Null(own.CompleteBasketFeedback!.Performance);

        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var userId = await db.Suppliers.Where(row => row.Id == owner.Id).Select(row => row.ApplicationUserId).SingleAsync();
        var version = await db.Users.Where(row => row.Id == userId).Select(row => row.TokenVersion).SingleAsync();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtOptions.SubjectClaimType, userId.ToString())], "Fixture"));
        var account = new AuthenticatedJwtAccount(userId, version);
        foreach (var readsBeforeDeadline in new[] { 0, 1 })
        {
            var service = ActivatorUtilities.CreateInstance<SupplierBidService>(services,
                new DeadlineClock(request.EndAtUtc!.Value, readsBeforeDeadline));
            var atDeadline = await service.GetRankingFeedbackAsync(owner.Id, bid.Id, principal, account, default);
            Assert.Equal(SupplierBidOutcome.Conflict, atDeadline.Outcome);
            Assert.Null(atDeadline.Feedback);
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests SET Status = 1, StartAtUtc = DATEADD(day,1,StartAtUtc),
                EndAtUtc = DATEADD(day,1,EndAtUtc) WHERE Id = {request.Id}
            """);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Get, path, owner.Token);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests SET StartAtUtc = {request.StartAtUtc}, EndAtUtc = {request.EndAtUtc}
                WHERE Id = {request.Id}
            """);
        // A persisted Scheduled status becomes effectively Open when StartAtUtc passes.
        await Expect(HttpStatusCode.OK, HttpMethod.Get, path, owner.Token);
        await Expire(request.Id);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Get, path, owner.Token);

        foreach (var status in new[] { BiddingRequestStatus.Awarded, BiddingRequestStatus.Expired })
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.BiddingRequests SET Status = {(int)status} WHERE Id = {request.Id}
                """);
            await Expect(HttpStatusCode.Conflict, HttpMethod.Get, path, owner.Token);
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests SET Status = 4, CancelledAtUtc = SYSUTCDATETIME(),
                CancellationReason = 'Cancelled for verification' WHERE Id = {request.Id}
            """);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Get, path, owner.Token);
    }

    [Fact]
    public async Task RankingFeedbackUsesAnonymousBandsPerCohortWithoutChangingData()
    {
        var buyer = await BuyerToken();
        var owner = await NewSupplier();
        var competitorA = await NewSupplier();
        var competitorB = await NewSupplier();
        var partial = await NewSupplier();
        var category = fixture.RegistrationCategoryId;
        var ownProduct = await AddProduct(owner.Id, category, 15);
        var aProduct = await AddProduct(competitorA.Id, category, 15);
        var bProduct = await AddProduct(competitorB.Id, category, 15);
        var partialProduct = await AddProduct(partial.Id, category, 15);
        var request = await Publish(buyer, await NewRequest(buyer, [Requirement(category), Requirement(category)]));
        var first = request.Items[0];
        var second = request.Items[1];
        var bid = await Submit(owner.Token, request, [QuoteItem(first, ownProduct), QuoteItem(second, ownProduct)]);
        var revised = await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Put, $"{Bids}/{bid.Id}", owner.Token,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), RowVersion = bid.RowVersion,
                Items = [QuoteItem(first, ownProduct) with { UnitPrice = 35 }, QuoteItem(second, ownProduct) with { UnitPrice = 35 }] });
        await Submit(competitorA.Token, request,
            [QuoteItem(first, aProduct) with { UnitPrice = 19.23m }, QuoteItem(second, aProduct) with { UnitPrice = 19.23m }]);
        var b = await Submit(competitorB.Token, request,
            [QuoteItem(first, bProduct) with { UnitPrice = 70 }, QuoteItem(second, bProduct) with { UnitPrice = 70 }]);
        var partialBid = await Submit(partial.Token, request, [QuoteItem(second, partialProduct) with { UnitPrice = 10 }]);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(row => row.Id == aProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Name, "Competitor private marker"));
        var buyerRanking = await Read<BiddingRankingResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Buyer}/{request.Id}/ranking", buyer);
        Assert.Equal(2, buyerRanking.CompleteBasketRankings.Single(row => row.SupplierBidId == bid.Id).Rank);
        Assert.Equal(3, buyerRanking.ItemRankings[1].Offers.Single(row => row.SupplierBidId == bid.Id).Rank);
        var before = await Snapshot();
        var feedbackPath = $"{Bids}/{bid.Id}/ranking-feedback";
        using var raw = await Send(HttpMethod.Get, feedbackPath, owner.Token);
        Assert.Equal(HttpStatusCode.OK, raw.StatusCode);
        Assert.True(raw.Headers.CacheControl?.NoStore);
        var json = await raw.Content.ReadFromJsonAsync<JsonElement>();
        var feedback = json.Deserialize<SupplierRankingFeedbackResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(revised.RevisionNumber, feedback.RevisionNumber);
        Assert.Equal(new BiddingRankingFactors(60, 25, 15), feedback.FixedWeights);
        Assert.Equal(revised.TotalAmount, feedback.OwnQuotationTotal);
        Assert.True(feedback.FeedbackAvailable);
        Assert.Equal(100m, feedback.BasketCoveragePercentage);
        Assert.Equal(new[] { first.Id, second.Id }, feedback.ItemFeedback.Select(item => item.BiddingRequestItemId));
        Assert.Equal(35m, feedback.ItemFeedback[0].NegotiatedUnitPrice);
        Assert.Equal("middle-third", feedback.ItemFeedback[0].Feedback.Performance!.RankBand);
        Assert.Equal("middle-third", feedback.ItemFeedback[1].Feedback.Performance!.RankBand);
        Assert.Equal(new SupplierRankingPerformance("middle-third", "3-9", "middle-third", "upper-third", "upper-third"),
            feedback.CompleteBasketFeedback!.Performance);

        var safePerformance = json.GetProperty("completeBasketFeedback").GetProperty("performance");
        Assert.Equal(new[] { "comparableOfferCountBand", "deliveryBand", "priceBand", "rankBand", "warrantyBand" },
            safePerformance.EnumerateObject().Select(property => property.Name).Order());
        Assert.DoesNotContain("Competitor private marker", json.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("19.23", json.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("weightedScore", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("criterionScores", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("supplierBusinessName", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("supplierId", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Private destination", json.GetRawText(), StringComparison.Ordinal);

        var partialFeedback = await Read<SupplierRankingFeedbackResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Bids}/{partialBid.Id}/ranking-feedback", partial.Token);
        Assert.Null(partialFeedback.CompleteBasketFeedback);
        Assert.Equal(50m, partialFeedback.BasketCoveragePercentage);
        Assert.Equal("upper-third", Assert.Single(partialFeedback.ItemFeedback).Feedback.Performance!.RankBand);

        await Read<BiddingRankingResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Buyer}/{request.Id}/ranking?priceWeight=0&warrantyWeight=100&deliveryWeight=0", buyer);
        using var repeated = await Send(HttpMethod.Get, feedbackPath, owner.Token);
        Assert.Equal(json.GetRawText(), await repeated.Content.ReadAsStringAsync());
        Assert.Equal(before, await Snapshot());

        await Expect(HttpStatusCode.OK, HttpMethod.Post, $"{Bids}/{b.Id}/withdraw", competitorB.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = b.RowVersion, Reason = "No capacity" });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Get, $"{Bids}/{b.Id}/ranking-feedback", competitorB.Token);
        var smaller = await Read<SupplierRankingFeedbackResponse>(HttpStatusCode.OK, HttpMethod.Get, feedbackPath, owner.Token);
        Assert.True(smaller.FeedbackAvailable);
        Assert.False(smaller.CompleteBasketFeedback!.FeedbackAvailable);
        Assert.Null(smaller.CompleteBasketFeedback.Performance);
        Assert.Null(smaller.ItemFeedback[0].Feedback.Performance);
        Assert.NotNull(smaller.ItemFeedback[1].Feedback.Performance);

        async Task<string> Snapshot()
        {
            var parent = await db.BiddingRequests.AsNoTracking().Where(row => row.Id == request.Id)
                .Select(row => new { row.RowVersion, row.Status, row.UpdatedAtUtc }).SingleAsync();
            var bids = await db.SupplierBids.AsNoTracking().Where(row => row.BiddingRequestId == request.Id)
                .OrderBy(row => row.Id).Select(row => new
                {
                    row.Id, row.RowVersion, row.Status, row.CurrentRevisionNumber, row.TotalAmount,
                    Items = row.Items.OrderBy(item => item.Id).Select(item => new { item.Id, item.UnitPrice, item.Quantity }).ToArray(),
                    Revisions = row.Revisions.OrderBy(item => item.Id).Select(item => item.Snapshot).ToArray()
                }).ToArrayAsync();
            var products = await db.Set<Product>().Where(row => new[] { ownProduct, aProduct, bProduct, partialProduct }.Contains(row.Id))
                .OrderBy(row => row.Id).Select(row => new { row.Id, row.Price, row.StockQuantity }).ToArrayAsync();
            return JsonSerializer.Serialize(new { parent, bids, products, Orders = await db.Orders.CountAsync() });
        }
    }

    [Fact]
    public void OpenApiDocumentsSupplierBiddingResponses()
    {
        using var scope = fixture.Services.CreateScope();
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        AssertResponses(Requests, HttpMethod.Get, "200", "400", "401", "403");
        AssertResponses(Requests + "/{id}", HttpMethod.Get, "200", "400", "401", "403", "404");
        AssertResponses(Requests + "/{id}/bids", HttpMethod.Post, "201", "400", "401", "403", "404", "409");
        AssertResponses(Bids + "/{id}", HttpMethod.Put, "200", "400", "401", "403", "404", "409");
        AssertResponses(Bids + "/{id}/withdraw", HttpMethod.Post, "200", "400", "401", "403", "404", "409");
        AssertResponses(Bids, HttpMethod.Get, "200", "400", "401", "403");
        AssertResponses(Bids + "/{id}/ranking-feedback", HttpMethod.Get, "200", "400", "401", "403", "404", "409");
        var feedback = document.Paths[Bids + "/{id}/ranking-feedback"].Operations![HttpMethod.Get];
        Assert.Equal("id", Assert.Single(feedback.Parameters!).Name);

        void AssertResponses(string path, HttpMethod method, params string[] statusCodes) =>
            Assert.Equal(statusCodes, document.Paths[path].Operations![method].Responses!.Keys.Order().ToArray());
    }

    [Theory]
    [InlineData("submit")]
    [InlineData("revise")]
    [InlineData("withdraw")]
    public async Task ReachingDeadlineDuringSaveRollsBackQuotationChanges(string operation)
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var product = await AddProduct(supplier.Id, fixture.RegistrationCategoryId, 10);
        var request = await Publish(buyer, await NewRequest(buyer));
        var item = QuoteItem(request.Items[0], product);
        var original = operation == "submit" ? null : await Submit(supplier.Token, request, [item]);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<ApplicationDbContext>();
            var userId = await db.Suppliers.Where(row => row.Id == supplier.Id)
                .Select(row => row.ApplicationUserId).SingleAsync();
            var version = await db.Users.Where(row => row.Id == userId).Select(row => row.TokenVersion).SingleAsync();
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(JwtOptions.SubjectClaimType, userId.ToString())], "Fixture"));
            var account = new AuthenticatedJwtAccount(userId, version);
            var service = ActivatorUtilities.CreateInstance<SupplierBidService>(services, new DeadlineClock(request.EndAtUtc!.Value));
            var result = operation switch
            {
                "submit" => await service.SubmitAsync(supplier.Id, request.Id, new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [item] },
                    principal, account, default),
                "revise" => await service.ReviseAsync(supplier.Id, original!.Id,
                    new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [item with { UnitPrice = 50 }], RowVersion = original.RowVersion },
                    principal, account, default),
                _ => await service.WithdrawAsync(supplier.Id, original!.Id,
                    new WithdrawSupplierBid { OperationId = Guid.NewGuid(), Reason = "Withdraw", RowVersion = original.RowVersion },
                    principal, account, default)
            };
            Assert.Equal(SupplierBidOutcome.Conflict, result.Outcome);

            var details = ActivatorUtilities.CreateInstance<SupplierBidService>(services, new DeadlineClock(request.EndAtUtc.Value));
            Assert.Null(await details.GetRequestAsync(supplier.Id, request.Id, default));
        }

        await using var verification = fixture.Services.CreateAsyncScope();
        var persisted = verification.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var bid = await persisted.SupplierBids.Include(row => row.Items).Include(row => row.Revisions)
            .SingleOrDefaultAsync(row => row.BiddingRequestId == request.Id);
        if (original is null)
        {
            Assert.Null(bid);
            return;
        }

        Assert.NotNull(bid);
        Assert.Equal(SupplierBidStatus.Active, bid.Status);
        Assert.Equal(original.RowVersion, bid.RowVersion);
        Assert.Null(bid.WithdrawnAtUtc);
        Assert.Equal(original.TotalAmount, bid.TotalAmount);
        Assert.Equal(original.Items[0].Id, Assert.Single(bid.Items).Id);
        Assert.Equal(1, Assert.Single(bid.Revisions).RevisionNumber);
    }

    private sealed class DeadlineClock(DateTimeOffset deadline, int readsBeforeDeadline = 2) : TimeProvider
    {
        private int _reads;
        public override DateTimeOffset GetUtcNow() => ++_reads <= readsBeforeDeadline ? deadline.AddTicks(-1) : deadline;
    }

    [Fact]
    public async Task MigrationCanBeReversedAndReappliedWithoutDroppingBuyerRequestsOrSettings()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var supplierBids = Array.FindIndex(migrations, migration => migration.EndsWith("_AddSupplierBids", StringComparison.Ordinal));
        Assert.True(supplierBids > 0);
        Assert.EndsWith("_AddBuyerBiddingRequests", migrations[supplierBids - 1]);
        Assert.False(db.Database.HasPendingModelChanges());
        var buyer = await BuyerToken();
        var request = await NewRequest(buyer);
        var migrator = db.GetService<IMigrator>();
        try
        {
            await db.Notifications.Where(row => row.NotificationType == Ecommerce_Backend.Domain.Entities.Notification.NotificationType.BiddingUpdate)
                .ExecuteDeleteAsync();
            await migrator.MigrateAsync(migrations[supplierBids - 1]);
            Assert.True(await db.BiddingRequests.AnyAsync(row => row.Id == request.Id));
            Assert.True(await db.ReverseBiddingSettingsVersions.AnyAsync());
            Assert.Null(await db.Database.SqlQueryRaw<int?>("SELECT OBJECT_ID(N'dbo.BidRevisions') AS [Value]").SingleAsync());
        }
        finally
        {
            await migrator.MigrateAsync();
        }

        Assert.Equal(migrations, (await db.Database.GetAppliedMigrationsAsync()).ToArray());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task ExtensionMigrationRoundTripPreservesSettingsRequestsBidsAndRevisions()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var product = await AddProduct(supplier.Id, fixture.RegistrationCategoryId, 10);
        var request = await Publish(buyer, await NewRequest(buyer));
        var bid = await Submit(supplier.Token, request, [QuoteItem(request.Items[0], product)]);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var extensionIndex = Array.FindIndex(migrations, name => name.EndsWith("_AddBiddingExtensions", StringComparison.Ordinal));
        Assert.True(extensionIndex > 0);
        Assert.EndsWith("_AddSupplierBids", migrations[extensionIndex - 1]);
        var migrator = db.GetService<IMigrator>();
        var before = await Snapshot();
        try
        {
            await db.Notifications.Where(row => row.NotificationType == Ecommerce_Backend.Domain.Entities.Notification.NotificationType.BiddingUpdate)
                .ExecuteDeleteAsync();
            await migrator.MigrateAsync(migrations[extensionIndex - 1]);
            Assert.Null(await db.Database.SqlQueryRaw<int?>(
                "SELECT OBJECT_ID(N'dbo.BiddingExtensions') AS [Value]").SingleAsync());
            Assert.Equal(before, await Snapshot());
        }
        finally
        {
            await migrator.MigrateAsync();
        }
        Assert.Equal(before, await Snapshot());
        Assert.Empty(await db.BiddingExtensions.AsNoTracking().ToListAsync());
        Assert.False(db.Database.HasPendingModelChanges());

        async Task<string> Snapshot()
        {
            var parent = await db.BiddingRequests.AsNoTracking().Where(row => row.Id == request.Id)
                .Select(row => new { row.Id, row.RowVersion, row.SettingsVersionId, row.EndAtUtc }).SingleAsync();
            var policy = await db.ReverseBiddingSettingsVersions.AsNoTracking()
                .Where(row => row.Id == parent.SettingsVersionId).Select(row => new { row.Id, row.AwardWindowMinutes }).SingleAsync();
            var quote = await db.SupplierBids.AsNoTracking().Where(row => row.Id == bid.Id)
                .Select(row => new { row.Id, row.RowVersion, row.TotalAmount,
                    Revisions = row.Revisions.OrderBy(revision => revision.Id).Select(revision => revision.Snapshot).ToArray() })
                .SingleAsync();
            return JsonSerializer.Serialize(new { parent, policy, quote });
        }
    }

    [Fact]
    public async Task AllRoutesRequireSupplierAndDiscoveryIsScopedStableAndPrivate()
    {
        var buyer = await BuyerToken();
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var supplier = await NewSupplier();
        var pending = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var inactive = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, isActive: false);
        var pendingToken = fixture.IssueToken(pending.UserId, UserRoles.Supplier);
        var inactiveToken = fixture.IssueToken(inactive.UserId, UserRoles.Supplier);
        (HttpMethod Method, string Path)[] routes =
        [
            (HttpMethod.Get, Requests), (HttpMethod.Get, Requests + "/1"),
            (HttpMethod.Post, Requests + "/1/bids"), (HttpMethod.Put, Bids + "/1"),
            (HttpMethod.Post, Bids + "/1/withdraw"), (HttpMethod.Get, Bids)
        ];
        foreach (var (method, path) in routes)
        {
            await Expect(HttpStatusCode.Unauthorized, method, path, null);
            await Expect(HttpStatusCode.Forbidden, method, path, buyer);
            await Expect(HttpStatusCode.Forbidden, method, path, admin);
            using var denied = await Send(method, path, pendingToken);
            Assert.Contains(denied.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
            await Expect(HttpStatusCode.Unauthorized, method, path, inactiveToken);
        }

        var category = await AddCategory();
        await AssignCategory(supplier.Id, category);
        await AddProduct(supplier.Id, category, 5);
        await AddProduct(supplier.Id, category, 10);
        var alternate = await AddCategory();
        var draft = await NewRequest(buyer);
        var first = await Publish(buyer, await NewRequest(buyer, [Requirement(category), Requirement(alternate)]));
        var second = await Publish(buyer, await NewRequest(buyer, [Requirement(category)]));
        var scheduled = await Publish(buyer, await NewRequest(buyer, [Requirement(category)], DateTimeOffset.UtcNow.AddDays(3)));
        var cancelled = await Publish(buyer, await NewRequest(buyer, [Requirement(category)]));
        await Cancel(buyer, cancelled, HttpStatusCode.OK);
        var expired = await Publish(buyer, await NewRequest(buyer, [Requirement(category)]));
        await Expire(expired.Id);
        await Publish(buyer, await NewRequest(buyer, [Requirement(alternate)]));
        await Publish(buyer, await NewRequest(buyer, [Requirement(category) with { Quantity = 11 }]));

        var page1 = await Read<SupplierBiddingPage<SupplierRequestSummary>>(HttpStatusCode.OK,
            HttpMethod.Get, Requests + "?pageSize=1", supplier.Token);
        var page2 = await Read<SupplierBiddingPage<SupplierRequestSummary>>(HttpStatusCode.OK,
            HttpMethod.Get, Requests + "?page=2&pageSize=1", supplier.Token);
        Assert.Equal(2, page1.TotalCount);
        Assert.Equal(first.Id, Assert.Single(page1.Items).Id);
        Assert.Equal(second.Id, Assert.Single(page2.Items).Id);
        Assert.Equal(1, page1.Items[0].ApplicableItemCount);
        var nonmatching = await Read<SupplierBiddingPage<SupplierRequestSummary>>(HttpStatusCode.OK,
            HttpMethod.Get, Requests + $"?categoryId={alternate}", supplier.Token);
        Assert.Empty(nonmatching.Items);
        foreach (var hidden in new[] { draft, scheduled, cancelled, expired })
            await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Requests}/{hidden.Id}", supplier.Token);

        using var detail = await Send(HttpMethod.Get, $"{Requests}/{first.Id}", supplier.Token);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var json = await detail.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.GetProperty("request").TryGetProperty("buyerId", out _));
        Assert.False(json.GetProperty("request").TryGetProperty("deliveryLocation", out _));
        Assert.Null(json.GetProperty("ownBid").Deserialize<SupplierBidResponse>());
        Assert.Equal(new[] { true, false }, json.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("canQuote").GetBoolean()).ToArray());
    }

    [Fact]
    public async Task SubmissionValidatesBasketOwnershipStockAndPriceAndCapturesInitialSnapshot()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var otherSupplier = await NewSupplier();
        var category = fixture.RegistrationCategoryId;
        var alternate = await AddCategory();
        await AssignCategory(supplier.Id, alternate);
        var product = await AddProduct(supplier.Id, category, 3);
        var secondProduct = await AddProduct(supplier.Id, category, 5);
        var foreign = await AddProduct(otherSupplier.Id, category, 100);
        var wrongCategory = await AddProduct(supplier.Id, alternate, 50);
        var unavailable = await AddProduct(supplier.Id, category, 50, ProductStatus.Draft);
        var request = await Publish(buyer, await NewRequest(buyer, [Requirement(category), Requirement(category)]));
        var other = await Publish(buyer, await NewRequest(buyer));
        var first = QuoteItem(request.Items[0], product);
        var second = QuoteItem(request.Items[1], secondProduct);
        var path = $"{Requests}/{request.Id}/bids";

        foreach (var invalid in new SupplierBidItemInput[][]
        {
            [], [first with { Quantity = 1 }], [first with { UnitPrice = 0 }],
            [first with { UnitPrice = 1.001m }], [first with { ProductId = foreign }],
            [first with { ProductId = wrongCategory }], [first with { ProductId = unavailable }],
            [first with { ProductId = int.MaxValue }], [first with { DeliveryDays = 0 }],
            [first with { WarrantyMonths = 121 }],
            [first with { BiddingRequestItemId = other.Items[0].Id }],
            [first, first], [first, second with { ProductId = product }],
            [first with { UnitPrice = BiddingRequest.MaximumBudget }]
        })
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, path, supplier.Token, new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = invalid });

        var excessive = await Publish(buyer, await NewRequest(buyer, [Requirement(category) with { Quantity = 4 }]));
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, $"{Requests}/{excessive.Id}/bids", supplier.Token,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [QuoteItem(excessive.Items[0], product)] });
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, path, supplier.Token, new { items = new[] { first }, supplierId = 70 });
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, path, supplier.Token, new { items = new[] { first }, totalAmount = 0 });

        var multi = await Submit(supplier.Token, request, [first, second with { UnitPrice = 10.25m }]);
        Assert.Equal(61.50m, multi.TotalAmount);
        Assert.Equal(new[] { 41m, 20.50m }, multi.Items.Select(item => item.LineTotal));
        Assert.Equal(1, multi.RevisionNumber);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, supplier.Token, new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [first] });
        var partial = await Submit(otherSupplier.Token, request, [QuoteItem(request.Items[1], foreign)]);
        Assert.Single(partial.Items);

        var ownDetail = await Read<SupplierRequestDetail>(HttpStatusCode.OK, HttpMethod.Get, $"{Requests}/{request.Id}", supplier.Token);
        Assert.Equal(multi.Id, ownDetail.OwnBid?.Id);
        var own = await Read<SupplierBiddingPage<SupplierBidResponse>>(HttpStatusCode.OK, HttpMethod.Get,
            Bids + "?status=Active&pageSize=1", supplier.Token);
        Assert.Equal(multi.Id, Assert.Single(own.Items).Id);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Put, $"{Bids}/{multi.Id}", otherSupplier.Token,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [first], RowVersion = multi.RowVersion });
        await Expect(HttpStatusCode.NotFound, HttpMethod.Post, $"{Bids}/{multi.Id}/withdraw", otherSupplier.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = multi.RowVersion, Reason = "Other supplier" });

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var initial = await db.BidRevisions.SingleAsync(row => row.SupplierBidId == multi.Id);
        using var snapshot = JsonDocument.Parse(initial.Snapshot);
        Assert.Equal(61.50m, snapshot.RootElement.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(2, snapshot.RootElement.GetProperty("items").GetArrayLength());
        var unchanged = await db.Set<Product>().SingleAsync(row => row.Id == product);
        Assert.Equal(3, unchanged.StockQuantity);
        Assert.Equal(900, unchanged.Price);
    }

    [Fact]
    public async Task RevisionsAreAtomicAndImmutableAndWithdrawalIsTerminal()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var product = await AddProduct(supplier.Id, fixture.RegistrationCategoryId, 20);
        var request = await Publish(buyer, await NewRequest(buyer, [Requirement(fixture.RegistrationCategoryId),
            Requirement(fixture.RegistrationCategoryId)]));
        var first = QuoteItem(request.Items[0], product);
        var second = QuoteItem(request.Items[1], product);
        var initial = await Submit(supplier.Token, request, [first, second]);
        await Cancel(buyer, request, HttpStatusCode.Conflict);
        var edit = new SaveSupplierBid
        { OperationId = Guid.NewGuid(),
            Items = [second with { UnitPrice = 30 }], RowVersion = initial.RowVersion, Terms = "Updated terms",
            RevisionReason = "Removed first item"
        };
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Put, $"{Bids}/{initial.Id}", supplier.Token,
            edit with { RowVersion = [1] });
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(row => row.Id == product)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 1));
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Put, $"{Bids}/{initial.Id}", supplier.Token, edit);
        Assert.Equal(1, await db.BidRevisions.CountAsync(row => row.SupplierBidId == initial.Id));
        await db.Set<Product>().Where(row => row.Id == product)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 20));
        var concurrentEdit = edit with { OperationId = Guid.NewGuid(), Terms = "Concurrent terms" };
        var attempts = await Task.WhenAll(Send(HttpMethod.Put, $"{Bids}/{initial.Id}", supplier.Token, edit),
            Send(HttpMethod.Put, $"{Bids}/{initial.Id}", supplier.Token, concurrentEdit));
        using var response1 = attempts[0];
        using var response2 = attempts[1];
        var winner = Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.Conflict);
        var revised = (await winner.Content.ReadFromJsonAsync<SupplierBidResponse>())!;
        Assert.Equal(2, revised.RevisionNumber);
        Assert.Equal(60m, revised.TotalAmount);
        Assert.Equal(second.BiddingRequestItemId, Assert.Single(revised.Items).BiddingRequestItemId);
        var committedEdit = response1.StatusCode == HttpStatusCode.OK ? edit : concurrentEdit;
        var replayedEdit = await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Put, $"{Bids}/{initial.Id}", supplier.Token, committedEdit);
        Assert.Equal(revised.Id, replayedEdit.Id);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, $"{Bids}/{initial.Id}/withdraw", supplier.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = revised.RowVersion, Reason = " " });
        var withdrawn = await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Post, $"{Bids}/{initial.Id}/withdraw",
            supplier.Token, new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = revised.RowVersion, Reason = " No capacity " });
        Assert.Equal(SupplierBidStatus.Withdrawn, withdrawn.Status);
        Assert.Equal("No capacity", withdrawn.WithdrawalReason);
        Assert.NotNull(withdrawn.WithdrawnAtUtc);
        Assert.Equal(2, withdrawn.RevisionNumber);
        Assert.Single(withdrawn.Items);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Put, $"{Bids}/{initial.Id}", supplier.Token,
            edit with { RowVersion = withdrawn.RowVersion });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Requests}/{request.Id}/bids", supplier.Token,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [first] });
        await Cancel(buyer, request, HttpStatusCode.OK);

        var history = await db.BidRevisions.Where(row => row.SupplierBidId == initial.Id)
            .OrderBy(row => row.RevisionNumber).ToArrayAsync();
        Assert.Equal(new[] { 1, 2 }, history.Select(row => row.RevisionNumber));
        using var before = JsonDocument.Parse(history[0].Snapshot);
        using var after = JsonDocument.Parse(history[1].Snapshot);
        Assert.Equal(2, before.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(1, after.RootElement.GetProperty("items").GetArrayLength());
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.BidRevisions SET Reason = 'Tampered' WHERE Id = {history[0].Id}"));
        Assert.Equal(51001, error.Number);
        var deletion = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE dbo.BidRevisions WHERE Id = {history[0].Id}"));
        Assert.Equal(51001, deletion.Number);
    }

    [Fact]
    public async Task LifecycleCountsQuotationsAndMatchesCancellationBeforeAndAfterWithdrawal()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var category = fixture.RegistrationCategoryId;
        var product = await AddProduct(supplier.Id, category, 10);
        var request = await Publish(buyer, await NewRequest(buyer));
        var bid = await Submit(supplier.Token, request, [QuoteItem(request.Items[0], product)]);
        var path = $"{Buyer}/{request.Id}/lifecycle";
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var before = await Snapshot();

        var active = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(BiddingRequestStatus.Open, active.Status);
        Assert.Equal(new BiddingLifecycleQuotationCounts(1, 0), active.Quotations);
        Assert.Equal(1, active.Quotations.TotalQuotationCount);
        Assert.False(active.Actions.CanCancel);
        Assert.Contains("active quotation", active.Actions.CancellationUnavailableReason);
        Assert.True(active.Actions.CanCompare && active.Actions.CanViewRanking);
        Assert.False(active.Actions.CanEditDraft || active.Actions.CanDeleteDraft || active.Actions.CanPublish);
        Assert.Equal((long)Math.Ceiling((request.EndAtUtc!.Value - active.ServerTimeUtc).TotalSeconds),
            active.Countdowns.SecondsUntilClose);
        await Expect(HttpStatusCode.OK, HttpMethod.Get, $"{Buyer}/{request.Id}/comparison", buyer);
        await Expect(HttpStatusCode.OK, HttpMethod.Get, $"{Buyer}/{request.Id}/ranking", buyer);
        await Cancel(buyer, request, HttpStatusCode.Conflict);

        using var repeated = await Send(HttpMethod.Get, path, buyer);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        var json = await repeated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain("Private destination", json.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("changedByAdminUserId", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("changeReason", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("supplierId", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unitPrice", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new[] { "activeQuotationCount", "totalQuotationCount", "withdrawnQuotationCount" },
            json.GetProperty("quotations").EnumerateObject().Select(property => property.Name).Order());
        Assert.Equal(before, await Snapshot());

        await Expect(HttpStatusCode.OK, HttpMethod.Post, $"{Bids}/{bid.Id}/withdraw", supplier.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = bid.RowVersion, Reason = "No capacity" });
        var withdrawn = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(new BiddingLifecycleQuotationCounts(0, 1), withdrawn.Quotations);
        Assert.True(withdrawn.Actions.CanCancel);
        Assert.Null(withdrawn.Actions.CancellationUnavailableReason);
        await Cancel(buyer, request, HttpStatusCode.OK);

        async Task<string> Snapshot()
        {
            var parent = await db.BiddingRequests.AsNoTracking().Where(row => row.Id == request.Id)
                .Select(row => new { row.RowVersion, row.Status, row.UpdatedAtUtc }).SingleAsync();
            var quote = await db.SupplierBids.AsNoTracking().Where(row => row.Id == bid.Id)
                .Select(row => new { row.RowVersion, row.Status, row.CurrentRevisionNumber }).SingleAsync();
            return JsonSerializer.Serialize(new { parent, quote });
        }
    }

    [Fact]
    public async Task DeadlineAndConcurrentSubmissionCancellationRespectTheSameRequestLock()
    {
        var buyer = await BuyerToken();
        var supplier = await NewSupplier();
        var product = await AddProduct(supplier.Id, fixture.RegistrationCategoryId, 10);
        var racing = await Publish(buyer, await NewRequest(buyer));
        var quote = new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [QuoteItem(racing.Items[0], product)] };
        var submit = Send(HttpMethod.Post, $"{Requests}/{racing.Id}/bids", supplier.Token, quote);
        var cancel = Send(HttpMethod.Post, $"{Buyer}/{racing.Id}/cancel", buyer, new { operationId = Guid.NewGuid(), racing.RowVersion, reason = "Buyer changed plans" });
        await Task.WhenAll(submit, cancel);
        using var bidResponse = await submit;
        using var cancelResponse = await cancel;
        if (bidResponse.StatusCode == HttpStatusCode.Created)
            Assert.Equal(HttpStatusCode.Conflict, cancelResponse.StatusCode);
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, bidResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
        }
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(bidResponse.StatusCode == HttpStatusCode.Created,
            await db.SupplierBids.AnyAsync(bid => bid.BiddingRequestId == racing.Id));
        var racedRequest = await db.BiddingRequests.AsNoTracking().SingleAsync(row => row.Id == racing.Id);
        Assert.Equal(cancelResponse.StatusCode == HttpStatusCode.OK, racedRequest.Status == BiddingRequestStatus.Cancelled);

        var concurrent = await Publish(buyer, await NewRequest(buyer));
        var input = new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [QuoteItem(concurrent.Items[0], product)] };
        var submissions = await Task.WhenAll(Send(HttpMethod.Post, $"{Requests}/{concurrent.Id}/bids", supplier.Token, input),
            Send(HttpMethod.Post, $"{Requests}/{concurrent.Id}/bids", supplier.Token, input));
        using var first = submissions[0];
        using var second = submissions[1];
        Assert.All(submissions, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var bodies = await Task.WhenAll(submissions.Select(response => response.Content.ReadFromJsonAsync<SupplierBidResponse>()));
        Assert.Equal(bodies[0]!.Id, bodies[1]!.Id);
        var bid = bodies[0]!;
        await Expire(concurrent.Id);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Put, $"{Bids}/{bid.Id}", supplier.Token, input with { RowVersion = bid.RowVersion });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Bids}/{bid.Id}/withdraw", supplier.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = bid.RowVersion, Reason = "Late" });
        var recoveredSubmission = await Read<SupplierBidResponse>(HttpStatusCode.Created, HttpMethod.Post,
            $"{Requests}/{concurrent.Id}/bids", supplier.Token, input);
        Assert.Equal(bid.Id, recoveredSubmission.Id);

        var future = await Publish(buyer, await NewRequest(buyer, start: DateTimeOffset.UtcNow.AddHours(12)));
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Requests}/{future.Id}/bids", supplier.Token,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = [QuoteItem(future.Items[0], product)] });
    }

    private BiddingRequestItemInput Requirement(int category) =>
        new() { CategoryId = category, ProductName = "Keyboard", Quantity = 2, Specifications = "USB" };

    private static SupplierBidItemInput QuoteItem(BiddingRequestItemResponse item, int product) =>
        new() { BiddingRequestItemId = item.Id, ProductId = product, Quantity = item.Quantity,
            UnitPrice = 20.50m, DeliveryDays = 4, WarrantyMonths = 12, Specifications = "USB-C", Terms = "Packaged" };

    private async Task<string> BuyerToken()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        return fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
    }

    private async Task<(int Id, string Token)> NewSupplier()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [fixture.RegistrationCategoryId]);
        return (supplier.SupplierId, fixture.IssueToken(supplier.UserId, UserRoles.Supplier));
    }

    private async Task<int> AddCategory()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var parent = await db.Set<Category>().Where(row => row.Id == fixture.RegistrationCategoryId)
            .Select(row => row.ParentId).SingleAsync();
        var suffix = Guid.NewGuid().ToString("N");
        var category = new Category { ParentId = parent, Name = $"Bidding test {suffix}", Code = $"bid-{suffix}" };
        db.Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private async Task AssignCategory(int supplierId, int categoryId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Add(new SupplierCategory { SupplierId = supplierId, CategoryId = categoryId });
        await db.SaveChangesAsync();
    }

    private async Task<int> AddProduct(int supplier, int category, int stock, ProductStatus status = ProductStatus.Published)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new Product { SupplierId = supplier, CategoryId = category, Name = "Catalogue keyboard",
            Description = "Integration stock", Price = 900, StockQuantity = stock, CreatedAt = DateTime.UtcNow };
        db.Add(product);
        db.Entry(product).Property(nameof(Product.Status)).CurrentValue = status;
        await db.SaveChangesAsync();
        return product.Id;
    }

    private async Task Expire(long id)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests SET PublishedAtUtc = DATEADD(day,-10,PublishedAtUtc),
                StartAtUtc = DATEADD(day,-10,StartAtUtc), EndAtUtc = DATEADD(day,-10,EndAtUtc) WHERE Id = {id}
            """);
    }

    private Task<BiddingRequestResponse> NewRequest(string token, BiddingRequestItemInput[]? items = null,
        DateTimeOffset? start = null) =>
        Read<BiddingRequestResponse>(HttpStatusCode.Created, HttpMethod.Post, Buyer, token,
            new SaveBiddingDraft { Title = "Office purchase", DeliveryLocation = "Private destination",
                Items = items ?? [Requirement(fixture.RegistrationCategoryId)], RequestedStartAtUtc = start });

    private Task<BiddingRequestResponse> Publish(string token, BiddingRequestResponse draft) =>
        Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post, $"{Buyer}/{draft.Id}/publish", token, new { operationId = Guid.NewGuid(), draft.RowVersion });

    private Task Cancel(string buyer, BiddingRequestResponse request, HttpStatusCode expected) =>
        Expect(expected, HttpMethod.Post, $"{Buyer}/{request.Id}/cancel", buyer, new { operationId = Guid.NewGuid(), request.RowVersion, reason = "Changed plans" });

    private Task<SupplierBidResponse> Submit(string supplier, BiddingRequestResponse request, SupplierBidItemInput[] items) =>
        Read<SupplierBidResponse>(HttpStatusCode.Created, HttpMethod.Post, $"{Requests}/{request.Id}/bids",
            supplier, new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = items, Terms = "Net 30" });

    private async Task<T> Read<T>(HttpStatusCode expected, HttpMethod method, string path, string token, object? body = null)
    {
        using var response = await Send(method, path, token, body);
        Assert.Equal(expected, response.StatusCode);
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }

    private async Task Expect(HttpStatusCode expected, HttpMethod method, string path, string? token, object? body = null)
    {
        using var response = await Send(method, path, token, body);
        Assert.Equal(expected, response.StatusCode);
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }
}
