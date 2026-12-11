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
using static Ecommerce_Backend.Application.DTOs.Bidding.BiddingAwardEligibilityReason;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class SupplierBidsIntegrationTests
{
    [Fact]
    public async Task AwardEligibilityRequiresBuyerOwnershipAndAnUnexpiredClosedRequest()
    {
        var buyer = await BuyerToken();
        var otherBuyer = await BuyerToken();
        var supplier = await NewSupplier();
        var draft = await NewRequest(buyer);
        var open = await Publish(buyer, await NewRequest(buyer));
        var scheduled = await Publish(buyer, await NewRequest(buyer, start: DateTimeOffset.UtcNow.AddHours(12)));
        var cancelled = await Publish(buyer, await NewRequest(buyer));
        await Cancel(buyer, cancelled, HttpStatusCode.OK);

        var path = AwardEligibilityPath(open.Id);
        var pathV2 = $"{Buyer}/v2/{open.Id}/award-eligible-bids";
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, pathV2, null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, pathV2, supplier.Token);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, pathV2, otherBuyer);
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, path, null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, supplier.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin));
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path + "?buyerId=1", otherBuyer);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, AwardEligibilityPath(long.MaxValue), buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, AwardEligibilityPath(0), buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, $"{Buyer}/not-a-number/award-eligible-bids", buyer);
        foreach (var query in new[] { "?page=0", "?pageSize=0", "?pageSize=101", "?page=2147483647" })
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, path + query, buyer);
        foreach (var request in new[] { draft, open, scheduled, cancelled })
            await Expect(HttpStatusCode.Conflict, HttpMethod.Get, AwardEligibilityPath(request.Id), buyer);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await CloseForAwardEligibility(db, open.Id);
        var empty = await Read<BiddingAwardEligibilityResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        var emptyV2 = await Read<BiddingAwardEligibilityV2>(HttpStatusCode.OK, HttpMethod.Get, pathV2, buyer);
        Assert.Equal(open.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), emptyV2.BiddingRequestId);
        Assert.Equal(open.Items.Select(item => item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), emptyV2.MissingEligibleRequestItemIds);
        Assert.Equal(BiddingRequestStatus.Closed, empty.EffectiveStatus);
        Assert.Equal(open.SettingsVersionId, empty.SettingsVersionId);
        Assert.Equal(0, empty.TotalActiveQuotationCount);
        Assert.Equal(0, empty.EligibleQuotationCount);
        Assert.Equal(0, empty.CompleteBasketEligibleQuotationCount);
        Assert.Equal(1, empty.Page);
        Assert.Equal(25, empty.PageSize);
        Assert.Empty(empty.Quotations);
        Assert.Equal(open.Items.Select(item => item.Id), empty.MissingEligibleRequestItemIds);
        var lifecycle = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get, $"{Buyer}/{open.Id}/lifecycle", buyer);
        Assert.True(lifecycle.FutureActions.AwardEligibilityAvailable);
        Assert.False(lifecycle.FutureActions.AwardSubmissionAvailable);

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
    public async Task AwardEligibilityUsesCurrentRevisionsAndStockAndCountsAcrossPagesWithoutWriting()
    {
        var buyer = await BuyerToken();
        var aggregate = await NewSupplier();
        var complete = await NewSupplier();
        var partial = await NewSupplier();
        var withdrawn = await NewSupplier();
        var category = fixture.RegistrationCategoryId;
        var aggregateProduct = await AddProduct(aggregate.Id, category, 4);
        var completeProduct = await AddProduct(complete.Id, category, 4);
        var partialProduct = await AddProduct(partial.Id, category, 2);
        var withdrawnProduct = await AddProduct(withdrawn.Id, category, 4);
        var request = await Publish(buyer, await NewRequest(buyer, [Requirement(category), Requirement(category)]));
        var first = request.Items[0];
        var second = request.Items[1];
        var shared = await Submit(aggregate.Token, request, [QuoteItem(first, aggregateProduct), QuoteItem(second, aggregateProduct)]);
        var full = await Submit(complete.Token, request, [QuoteItem(first, completeProduct), QuoteItem(second, completeProduct)]);
        var original = await Submit(partial.Token, request, [QuoteItem(first, partialProduct)]);
        var revised = await Read<SupplierBidResponse>(HttpStatusCode.OK, HttpMethod.Put, $"{Bids}/{original.Id}", partial.Token,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), RowVersion = original.RowVersion, Items = [QuoteItem(second, partialProduct) with { UnitPrice = 30m }] });
        var removed = await Submit(withdrawn.Token, request, [QuoteItem(first, withdrawnProduct)]);
        await Expect(HttpStatusCode.OK, HttpMethod.Post, $"{Bids}/{removed.Id}/withdraw", withdrawn.Token,
            new WithdrawSupplierBid { OperationId = Guid.NewGuid(), RowVersion = removed.RowVersion, Reason = "Unavailable" });

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(product => product.Id == aggregateProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(product => product.StockQuantity, 3));
        await db.Set<Product>().Where(product => product.Id == partialProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(product => product.Price, 999m));
        await CloseForAwardEligibility(db, request.Id);
        var before = await Snapshot();
        var path = AwardEligibilityPath(request.Id);
        var page = await Read<BiddingAwardEligibilityResponse>(HttpStatusCode.OK, HttpMethod.Get, path + "?pageSize=1", buyer);
        Assert.Equal(3, page.TotalActiveQuotationCount);
        Assert.Equal(3, page.EligibleQuotationCount);
        Assert.Equal(1, page.CompleteBasketEligibleQuotationCount);
        Assert.Empty(page.MissingEligibleRequestItemIds);
        var aggregateQuote = Assert.Single(page.Quotations);
        Assert.Equal(shared.Id, aggregateQuote.SupplierBidId);
        Assert.True(aggregateQuote.CoversCompleteBasket);
        Assert.All(aggregateQuote.Items, item => Assert.True(item.IsEligible));
        Assert.False(aggregateQuote.IsWholeQuotationStockFeasible);
        Assert.False(aggregateQuote.IsCompleteBasketEligible);
        Assert.Contains(AggregateStockInsufficient, aggregateQuote.ReasonCodes);

        page = await Read<BiddingAwardEligibilityResponse>(HttpStatusCode.OK, HttpMethod.Get, path + "?page=2&pageSize=1", buyer);
        var fullQuote = Assert.Single(page.Quotations);
        Assert.Equal(full.Id, fullQuote.SupplierBidId);
        Assert.True(fullQuote.IsWholeQuotationStockFeasible);
        Assert.True(fullQuote.IsCompleteBasketEligible);
        Assert.Equal(100m, fullQuote.EligibleBasketCoveragePercentage);

        page = await Read<BiddingAwardEligibilityResponse>(HttpStatusCode.OK, HttpMethod.Get, path + "?page=3&pageSize=1", buyer);
        var partialQuote = Assert.Single(page.Quotations);
        Assert.Equal(revised.Id, partialQuote.SupplierBidId);
        Assert.Equal(revised.RowVersion, partialQuote.QuotationRowVersion);
        Assert.Equal(2, partialQuote.LatestRevisionNumber);
        Assert.Equal(60m, partialQuote.NegotiatedTotal);
        Assert.False(partialQuote.CoversCompleteBasket);
        Assert.True(partialQuote.IsWholeQuotationStockFeasible);
        Assert.False(partialQuote.IsCompleteBasketEligible);
        Assert.Equal(50m, partialQuote.EligibleBasketCoveragePercentage);
        var line = Assert.Single(partialQuote.Items);
        Assert.Equal(second.Id, line.BiddingRequestItemId);
        Assert.Equal(30m, line.NegotiatedUnitPrice);
        Assert.True(line.IsEligible);

        page = await Read<BiddingAwardEligibilityResponse>(HttpStatusCode.OK, HttpMethod.Get, path + "?page=4&pageSize=1", buyer);
        Assert.Empty(page.Quotations);
        Assert.Equal(3, page.EligibleQuotationCount);
        using var raw = await Send(HttpMethod.Get, path, buyer);
        var body = await raw.Content.ReadAsStringAsync();
        foreach (var privateField in new[] { "stockQuantity", "availableStock", "applicationUserId", "ownerContactName", "officialMail", "Private destination" })
            Assert.DoesNotContain(privateField, body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, await Snapshot());

        async Task<string> Snapshot()
        {
            var products = await db.Set<Product>().Where(row => row.Id == aggregateProduct || row.Id == completeProduct ||
                row.Id == partialProduct || row.Id == withdrawnProduct).OrderBy(row => row.Id)
                .Select(row => new { row.Id, row.StockQuantity }).ToArrayAsync();
            var bids = await db.SupplierBids.Where(row => row.BiddingRequestId == request.Id).OrderBy(row => row.Id)
                .Select(row => new { row.RowVersion, row.Status, row.CurrentRevisionNumber }).ToArrayAsync();
            var parent = await db.BiddingRequests.Where(row => row.Id == request.Id)
                .Select(row => new { row.Status, row.RowVersion }).SingleAsync();
            return JsonSerializer.Serialize(new { products, bids, parent, Orders = await db.Orders.CountAsync() });
        }
    }

    [Fact]
    public async Task AwardEligibilityReportsCurrentSupplierProductAndQuantityFailures()
    {
        var buyer = await BuyerToken();
        var category = fixture.RegistrationCategoryId;
        var request = await Publish(buyer, await NewRequest(buyer));
        var item = Assert.Single(request.Items);
        var offers = new List<(int Supplier, int Product, long Bid)>();
        for (var index = 0; index < 6; index++)
        {
            var supplier = await NewSupplier();
            var product = await AddProduct(supplier.Id, category, 2);
            var bid = await Submit(supplier.Token, request, [QuoteItem(item, product)]);
            offers.Add((supplier.Id, product, bid.Id));
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var account = await db.Suppliers.Where(row => row.Id == offers[0].Supplier)
            .Select(row => row.ApplicationUserId).SingleAsync();
        await db.Users.Where(row => row.Id == account).ExecuteUpdateAsync(update => update.SetProperty(row => row.IsActive, false));
        await db.Suppliers.Where(row => row.Id == offers[1].Supplier)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ApprovalStatus, SupplierApprovalStatus.Pending));
        await db.Set<Product>().Where(row => row.Id == offers[2].Product)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Status, ProductStatus.Deactivated));
        await db.Set<Product>().Where(row => row.Id == offers[3].Product)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.SupplierId, offers[2].Supplier));
        await db.Set<Product>().Where(row => row.Id == offers[4].Product)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 0));
        await db.SupplierBidItems.Where(row => row.SupplierBidId == offers[5].Bid)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Quantity, 1).SetProperty(row => row.LineTotal, 20.50m));
        await CloseForAwardEligibility(db, request.Id);

        var response = await Read<BiddingAwardEligibilityResponse>(HttpStatusCode.OK, HttpMethod.Get, AwardEligibilityPath(request.Id), buyer);
        Assert.Equal(6, response.TotalActiveQuotationCount);
        Assert.Equal(0, response.EligibleQuotationCount);
        Assert.Equal(0, response.CompleteBasketEligibleQuotationCount);
        Assert.Equal(item.Id, Assert.Single(response.MissingEligibleRequestItemIds));
        Assert.Equal(new[] { SupplierUnavailable, SupplierUnavailable, ProductUnavailable, ProductOwnershipMismatch,
            InsufficientStock, InvalidQuotationItem }, response.Quotations.Select(quote =>
            Assert.Single(Assert.Single(quote.Items).ReasonCodes)));
        Assert.All(response.Quotations, quote => Assert.False(Assert.Single(quote.Items).IsEligible));
        Assert.Null(Assert.Single(response.Quotations[3].Items).ProductName);
    }

    [Fact]
    public void AwardEligibilityHasOpenApiResponseAndPaginationMetadata()
    {
        using var scope = fixture.Services.CreateScope();
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = document.Paths[Buyer + "/{id}/award-eligible-bids"].Operations![HttpMethod.Get];
        Assert.Equal(new[] { "200", "400", "401", "403", "404", "409" }, operation.Responses!.Keys.Order());
        Assert.Equal(new[] { "id", "page", "pagesize" },
            operation.Parameters!.Select(parameter => parameter.Name!.ToLowerInvariant()).Order(StringComparer.Ordinal));
    }

    private static string AwardEligibilityPath(long id) => $"{Buyer}/{id}/award-eligible-bids";

    private static Task<int> CloseForAwardEligibility(ApplicationDbContext db, long id) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @now datetime2 = SYSUTCDATETIME();
            UPDATE dbo.BiddingRequests SET PublishedAtUtc = DATEADD(minute,-2,@now),
                StartAtUtc = DATEADD(minute,-2,@now), EndAtUtc = DATEADD(minute,-1,@now)
            WHERE Id = {id}
            """);
}
