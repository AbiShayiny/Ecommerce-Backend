using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BuyerBiddingOffersIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string RequestRoute = "/api/buyer/bidding/requests";

    [Fact]
    public async Task BuyerFinalizesCompleteItemAwardAndReadsOnlyItsImmutableAwardSnapshot()
    {
        var buyer = await NewBuyerAsync();
        var otherBuyer = await NewBuyerAsync();
        var categoryId = await CreateEligibleCategoryAsync();
        var firstSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var secondSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var unrelatedSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var request = await PublishAsync(buyer, Draft(Item(categoryId, 3), Item(categoryId, 5)));
        await OpenAsync(request.Id);
        var firstOffer = await SubmitOfferAsync(request, 0, firstSupplier.UserId, 10m);
        var secondOffer = await SubmitOfferAsync(request, 1, secondSupplier.UserId, 8m);
        await CloseAsync(request.Id);
        using var currentRequestResponse = await SendAsync(HttpMethod.Get, $"{RequestRoute}/{request.Id}", buyer);
        Assert.Equal(HttpStatusCode.OK, currentRequestResponse.StatusCode);
        var closedRequest = Assert.IsType<BiddingRequestResponse>(
            await currentRequestResponse.Content.ReadFromJsonAsync<BiddingRequestResponse>());

        var selection = new CreateBiddingAwardRequest
        {
            RequestRowVersion = closedRequest.RowVersion,
            Items =
            [
                new BiddingAwardSelection { BiddingRequestItemId = request.Items[0].Id, OfferId = firstOffer.Id },
                new BiddingAwardSelection { BiddingRequestItemId = request.Items[1].Id, OfferId = secondOffer.Id }
            ]
        };
        using var created = await SendAsync(HttpMethod.Post, $"{RequestRoute}/{request.Id}/award", buyer, selection);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var createdJson = await created.Content.ReadAsStringAsync();
        var award = Assert.IsType<BiddingAwardResponse>(System.Text.Json.JsonSerializer.Deserialize<BiddingAwardResponse>(
            createdJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.Equal(BiddingAwardStatus.Finalized, award.Status);
        Assert.Equal("LKR", award.Currency);
        Assert.Equal(70m, award.TotalAmount);
        Assert.Equal(2, award.Items.Count);
        Assert.Equal(new[] { 30m, 40m }, award.Items.Select(item => item.LineTotal).ToArray());
        Assert.DoesNotContain("supplierId", createdJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("buyer", createdJson, StringComparison.OrdinalIgnoreCase);

        using var read = await SendAsync(HttpMethod.Get, $"{RequestRoute}/{request.Id}/award", buyer);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var readAward = await read.Content.ReadFromJsonAsync<BiddingAwardResponse>();
        Assert.Equal(award.Id, readAward?.Id);
        using var hiddenFromOtherBuyer = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/award", otherBuyer);
        Assert.Equal(HttpStatusCode.NotFound, hiddenFromOtherBuyer.StatusCode);
        using var duplicate = await SendAsync(HttpMethod.Post, $"{RequestRoute}/{request.Id}/award", buyer, selection);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var conversionPath = $"{RequestRoute}/{request.Id}/award/order";
        using var otherBuyerConversion = await SendAsync(HttpMethod.Post, conversionPath, otherBuyer,
            new ConvertBiddingAwardToOrdersRequest { PaymentMethod = PaymentMethod.PayOnCollection });
        Assert.Equal(HttpStatusCode.NotFound, otherBuyerConversion.StatusCode);
        using var anonymousConversion = await SendAsync(HttpMethod.Post, conversionPath, null,
            new ConvertBiddingAwardToOrdersRequest { PaymentMethod = PaymentMethod.PayOnCollection });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousConversion.StatusCode);
        using var supplierConversion = await SendAsync(HttpMethod.Post, conversionPath,
            fixture.IssueToken(firstSupplier.UserId, UserRoles.Supplier),
            new ConvertBiddingAwardToOrdersRequest { PaymentMethod = PaymentMethod.PayOnCollection });
        Assert.Equal(HttpStatusCode.Forbidden, supplierConversion.StatusCode);

        var conversionRequest = new ConvertBiddingAwardToOrdersRequest
            { PaymentMethod = PaymentMethod.PayOnCollection };
        using (var invalidPayment = await SendAsync(HttpMethod.Post, conversionPath, buyer,
            new { paymentMethod = 999 }))
            Assert.Equal(HttpStatusCode.BadRequest, invalidPayment.StatusCode);
        using (var ineligibleCollection = await SendAsync(HttpMethod.Post, conversionPath, buyer, conversionRequest))
            Assert.Equal(HttpStatusCode.Conflict, ineligibleCollection.StatusCode);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(0, await db.Orders.CountAsync(x => x.BiddingAwardId == award.Id));
        }

        await SetSupplierCollectionEligibleAsync(firstSupplier.SupplierId);
        await SetSupplierCollectionEligibleAsync(secondSupplier.SupplierId);
        var pendingConversions = await Task.WhenAll(
            SendAsync(HttpMethod.Post, conversionPath, buyer, conversionRequest),
            SendAsync(HttpMethod.Post, conversionPath, buyer, conversionRequest));
        using var conversion = pendingConversions[0];
        using var concurrentRetry = pendingConversions[1];
        Assert.Equal(HttpStatusCode.OK, conversion.StatusCode);
        Assert.Equal(HttpStatusCode.OK, concurrentRetry.StatusCode);
        var conversionJson = await conversion.Content.ReadAsStringAsync();
        var converted = Assert.IsType<BiddingOrderConversionResponse>(
            System.Text.Json.JsonSerializer.Deserialize<BiddingOrderConversionResponse>(conversionJson,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.Equal(BiddingOrderConversionStatus.Converted, converted.Status);
        Assert.Equal(award.Currency, converted.Currency);
        Assert.Equal(70m, converted.Total);
        Assert.Equal(2, converted.Orders.Count);
        Assert.All(converted.Orders, order =>
        {
            Assert.Equal(OrderPaymentState.AwaitingPayment, order.OrderStatus);
            Assert.Equal(PaymentStatus.Unpaid, order.PaymentStatus);
            Assert.Single(order.Items);
        });
        var otherRequest = await PublishAsync(buyer, Draft(Item(categoryId, 1)));
        await AssertSnapshotOrderForeignKeyAsync(award.Id, firstSupplier.SupplierId, otherRequest.Id);

        var concurrentResult = await concurrentRetry.Content.ReadFromJsonAsync<BiddingOrderConversionResponse>();
        Assert.Equal(converted.Orders.Select(x => x.OrderId).Order(),
            concurrentResult!.Orders.Select(x => x.OrderId).Order());

        using var retry = await SendAsync(HttpMethod.Post, conversionPath, buyer, conversionRequest);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var retryResult = await retry.Content.ReadFromJsonAsync<BiddingOrderConversionResponse>();
        Assert.Equal(converted.Orders.Select(x => x.OrderId).Order(),
            retryResult!.Orders.Select(x => x.OrderId).Order());
        using var incompatibleRetry = await SendAsync(HttpMethod.Post, conversionPath, buyer,
            new ConvertBiddingAwardToOrdersRequest { PaymentMethod = PaymentMethod.OnlinePaymentAndCollect });
        Assert.Equal(HttpStatusCode.Conflict, incompatibleRetry.StatusCode);
        Assert.DoesNotContain("productName", conversionJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("specifications", conversionJson, StringComparison.OrdinalIgnoreCase);

        foreach (var order in converted.Orders)
        {
            using var buyerOrder = await SendAsync(HttpMethod.Get, $"/api/orders/{order.OrderId:D}", buyer);
            Assert.Equal(HttpStatusCode.OK, buyerOrder.StatusCode);
            var buyerDetails = await buyerOrder.Content.ReadFromJsonAsync<OrderDetailsResponse>();
            Assert.Empty(buyerDetails!.Items);
            Assert.Single(buyerDetails.BiddingItems);
            var supplierUserId = order.Items[0].BiddingRequestItemId == request.Items[0].Id
                ? firstSupplier.UserId : secondSupplier.UserId;
            using var supplierOrders = await SendAsync(HttpMethod.Get,
                $"/api/supplier/orders?orderId={order.OrderId:D}",
                fixture.IssueToken(supplierUserId, UserRoles.Supplier));
            Assert.Equal(HttpStatusCode.OK, supplierOrders.StatusCode);
            var supplierPage = await supplierOrders.Content.ReadFromJsonAsync<SupplierOrderListResponse>();
            var supplierOrder = Assert.Single(supplierPage!.Items);
            Assert.Single(supplierOrder.BiddingItems);
            Assert.Equal(order.Items[0].BiddingRequestItemId, supplierOrder.BiddingItems[0].BiddingRequestItemId);
            Assert.DoesNotContain("productName", await supplierOrders.Content.ReadAsStringAsync(),
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("specifications", await supplierOrders.Content.ReadAsStringAsync(),
                StringComparison.OrdinalIgnoreCase);
        }
        using (var otherSupplierOrders = await SendAsync(HttpMethod.Get,
            $"/api/supplier/orders?orderId={converted.Orders[0].OrderId:D}",
            fixture.IssueToken(unrelatedSupplier.UserId, UserRoles.Supplier)))
        {
            Assert.Equal(HttpStatusCode.OK, otherSupplierOrders.StatusCode);
            var otherPage = await otherSupplierOrders.Content.ReadFromJsonAsync<SupplierOrderListResponse>();
            Assert.Empty(otherPage!.Items);
        }
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var convertedOrderIds = converted.Orders.Select(x => x.OrderId).ToArray();
            Assert.Equal(2, await db.Orders.CountAsync(x => convertedOrderIds.Contains(x.Id) && x.BiddingAwardId == award.Id));
            Assert.Equal(2, await db.BiddingOrderItems.CountAsync(x => convertedOrderIds.Contains(x.OrderId)));
            Assert.Equal(0, await db.Orders.Where(x => convertedOrderIds.Contains(x.Id))
                .SelectMany(x => x.Items).CountAsync());
            Assert.All(await db.Payments.Where(x => convertedOrderIds.Contains(x.OrderId)).ToListAsync(),
                payment => Assert.Equal(PaymentStatus.Unpaid, payment.Status));
        }
    }

    [Fact]
    public async Task BuyerCanPageAndCompareClosedRequestsOffersWithoutSupplierIdentityOrPrivateData()
    {
        var buyer = await NewBuyerAsync();
        var otherBuyer = await NewBuyerAsync();
        var categoryId = await CreateEligibleCategoryAsync();
        var firstSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var secondSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var withdrawnSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var alternateCurrencySupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var request = await PublishAsync(buyer,
            Draft(Item(categoryId, 3), Item(categoryId, 5)));
        await OpenAsync(request.Id);
        var firstOffer = await SubmitOfferAsync(request, 0, firstSupplier.UserId, 10m);
        var secondOffer = await SubmitOfferAsync(request, 1, secondSupplier.UserId, 8m);
        var withdrawnOffer = await SubmitOfferAsync(request, 0, withdrawnSupplier.UserId, 7m);
        var alternateCurrencyOffer = await SubmitOfferAsync(request, 0, alternateCurrencySupplier.UserId, 11m);
        await SetOfferCurrencyAsync(alternateCurrencyOffer.Id, "USD");

        using var beforeClose = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers", buyer);
        Assert.Equal(HttpStatusCode.Conflict, beforeClose.StatusCode);
        await WithdrawAsync(withdrawnOffer, withdrawnSupplier.UserId);
        await CloseAsync(request.Id);

        using var anonymous = await fixture.Client.GetAsync($"{RequestRoute}/{request.Id}/offers");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var supplierToken = fixture.IssueToken(firstSupplier.UserId, UserRoles.Supplier);
        using var supplierResponse = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers", supplierToken);
        Assert.Equal(HttpStatusCode.Forbidden, supplierResponse.StatusCode);
        using var adminResponse = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers",
            fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin));
        Assert.Equal(HttpStatusCode.Forbidden, adminResponse.StatusCode);
        var inactive = await fixture.CreateUserAsync(UserRoles.Buyer, isActive: false);
        using var inactiveResponse = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers", fixture.IssueToken(inactive.UserId, UserRoles.Buyer));
        Assert.Equal(HttpStatusCode.Unauthorized, inactiveResponse.StatusCode);
        var revokedToken = await NewBuyerAsync();
        await RevokeSessionAsync(revokedToken);
        using var revokedResponse = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers", revokedToken);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedResponse.StatusCode);
        using var nonOwner = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers", otherBuyer);
        Assert.Equal(HttpStatusCode.NotFound, nonOwner.StatusCode);

        var beforeCount = await CountOffersAsync(request.Id);
        using var page1Response = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers?page=1&pageSize=1", buyer);
        Assert.Equal(HttpStatusCode.OK, page1Response.StatusCode);
        var listJson = await page1Response.Content.ReadAsStringAsync();
        var page1 = Assert.IsType<BuyerReceivedOffersPage>(System.Text.Json.JsonSerializer.Deserialize<BuyerReceivedOffersPage>(
            listJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(3, page1.TotalPages);
        Assert.Equal(BiddingRequestStatus.Closed, page1.RequestStatus);
        Assert.Single(page1.Offers);

        using var page2Response = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers?page=2&pageSize=1", buyer);
        var page2 = Assert.IsType<BuyerReceivedOffersPage>(
            await page2Response.Content.ReadFromJsonAsync<BuyerReceivedOffersPage>());
        Assert.Single(page2.Offers);
        Assert.NotEqual(page1.Offers[0].Id, page2.Offers[0].Id);
        var receivedPageOrder = new[] { page1.Offers[0], page2.Offers[0] }
            .Select(offer => offer.Id).ToArray();
        var expectedStableOrder = new[] { page1.Offers[0], page2.Offers[0] }
            .OrderByDescending(offer => offer.CreatedAtUtc).ThenByDescending(offer => offer.Id)
            .Select(offer => offer.Id).ToArray();
        Assert.Equal(expectedStableOrder, receivedPageOrder);

        using var invalidPage = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers?pageSize=101", buyer);
        Assert.Equal(HttpStatusCode.BadRequest, invalidPage.StatusCode);

        Assert.DoesNotContain("supplierId", listJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("buyerId", listJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", listJson, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(beforeCount, await CountOffersAsync(request.Id));

        var emptyRequest = await PublishAsync(buyer, Draft(Item(categoryId, 2)));
        await CloseAsync(emptyRequest.Id);
        using var emptyResponse = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{emptyRequest.Id}/offers", buyer);
        Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
        var emptyPage = Assert.IsType<BuyerReceivedOffersPage>(
            await emptyResponse.Content.ReadFromJsonAsync<BuyerReceivedOffersPage>());
        Assert.Empty(emptyPage.Offers);
        Assert.Equal(0, emptyPage.TotalCount);
        using var emptyComparisonResponse = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{emptyRequest.Id}/offers/compare", buyer);
        var emptyComparison = Assert.IsType<BuyerBiddingOfferComparison>(
            await emptyComparisonResponse.Content.ReadFromJsonAsync<BuyerBiddingOfferComparison>());
        Assert.Single(emptyComparison.Items);
        Assert.Empty(emptyComparison.Items[0].CompatibleQuotesByCurrency);
        Assert.Empty(emptyComparison.Items[0].IncompatibleQuantityQuotes);

        using var detailResponse = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers/{firstOffer.Id}", buyer);
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detailJson = await detailResponse.Content.ReadAsStringAsync();
        var detail = Assert.IsType<BuyerReceivedOfferDetail>(System.Text.Json.JsonSerializer.Deserialize<BuyerReceivedOfferDetail>(
            detailJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.Equal(30m, detail.TotalAmount);
        Assert.Equal(3, Assert.Single(detail.Items).RequestedQuantity);
        Assert.Equal(3, detail.Items[0].OfferedQuantity);
        Assert.DoesNotContain("supplierId", detailJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("buyerId", detailJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("targetBudget", detailJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("deliveryLocation", detailJson, StringComparison.OrdinalIgnoreCase);

        var secondRequest = await PublishAsync(buyer, Draft(Item(categoryId, 1)));
        await OpenAsync(secondRequest.Id);
        var secondRequestOffer = await SubmitOfferAsync(secondRequest, 0, secondSupplier.UserId, 6m);
        await CloseAsync(secondRequest.Id);
        using var crossRequest = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers/{secondRequestOffer.Id}", buyer);
        Assert.Equal(HttpStatusCode.NotFound, crossRequest.StatusCode);
        using var crossBuyer = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{secondRequest.Id}/offers/{secondRequestOffer.Id}", otherBuyer);
        Assert.Equal(HttpStatusCode.NotFound, crossBuyer.StatusCode);

        using var comparisonResponse = await SendAsync(HttpMethod.Get,
            $"{RequestRoute}/{request.Id}/offers/compare", buyer);
        Assert.Equal(HttpStatusCode.OK, comparisonResponse.StatusCode);
        var comparisonJson = await comparisonResponse.Content.ReadAsStringAsync();
        var comparison = Assert.IsType<BuyerBiddingOfferComparison>(
            System.Text.Json.JsonSerializer.Deserialize<BuyerBiddingOfferComparison>(
                comparisonJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.Equal(2, comparison.Items.Count);
        Assert.Equal(2, comparison.Items[0].CompatibleQuotesByCurrency.Count);
        Assert.Single(comparison.Items[1].CompatibleQuotesByCurrency);
        var compatibleQuotes = comparison.Items.SelectMany(item => item.CompatibleQuotesByCurrency)
            .SelectMany(group => group.Quotes).ToArray();
        Assert.DoesNotContain(compatibleQuotes, quote => quote.OfferId == withdrawnOffer.Id);
        Assert.All(compatibleQuotes, quote =>
        {
            Assert.True(quote.QuantityCompatible);
            Assert.Contains(quote.Currency, new[] { firstOffer.Currency, "USD" });
        });
        Assert.Equal(2, comparison.Items[0].CompatibleQuotesByCurrency
            .Select(group => group.Currency).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(alternateCurrencyOffer.Id, comparison.Items[0].CompatibleQuotesByCurrency
            .Single(group => group.Currency == "USD").Quotes.Single().OfferId);
        Assert.DoesNotContain("supplierId", comparisonJson, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(beforeCount, await CountOffersAsync(request.Id));
    }

    private async Task AssertSnapshotOrderForeignKeyAsync(long awardId, int supplierId, long otherRequestId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();

        var line = await db.BiddingOrderItems.AsNoTracking()
            .SingleAsync(item => item.BiddingAwardId == awardId && item.SupplierId == supplierId);
        var otherSupplierOrderId = await db.Orders.Where(order =>
                order.BiddingAwardId == awardId && order.SupplierId != supplierId)
            .Select(order => order.Id).SingleAsync();

        var normalOrderId = Guid.NewGuid();
        var otherAwardOrderId = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO [dbo].[BiddingAwards] ([BiddingRequestId], [Currency], [TotalAmount], [AwardedAtUtc])
            SELECT {otherRequestId}, [Currency], [TotalAmount], [AwardedAtUtc]
            FROM [dbo].[BiddingAwards] WHERE [Id] = {awardId};

            INSERT INTO [dbo].[Orders]
                ([Id], [BuyerUserId], [SupplierId], [Total], [Currency], [PaymentMethod], [PaymentState])
            SELECT {normalOrderId}, [BuyerUserId], [SupplierId], [Total], [Currency], [PaymentMethod], [PaymentState]
            FROM [dbo].[Orders] WHERE [Id] = {line.OrderId};

            INSERT INTO [dbo].[Orders]
                ([Id], [BuyerUserId], [SupplierId], [Total], [Currency], [PaymentMethod], [PaymentState],
                 [IsPickupEnrolled], [BiddingAwardId], [BiddingAwardKey])
            SELECT {otherAwardOrderId}, o.[BuyerUserId], o.[SupplierId], o.[Total], o.[Currency],
                   o.[PaymentMethod], o.[PaymentState], 1, a.[Id], a.[Id]
            FROM [dbo].[Orders] AS o CROSS JOIN [dbo].[BiddingAwards] AS a
            WHERE o.[Id] = {line.OrderId} AND a.[BiddingRequestId] = {otherRequestId};
            """);

        foreach (var invalidOrderId in new[] { normalOrderId, otherAwardOrderId, otherSupplierOrderId })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"""
                UPDATE [dbo].[BiddingOrderItems] SET [OrderId] = {invalidOrderId}
                WHERE [OrderId] = {line.OrderId} AND [BiddingAwardItemId] = {line.BiddingAwardItemId};
                """));
            Assert.Equal(547, error.Number);
            Assert.Contains("FK_BiddingOrderItems_Orders_Order_Supplier_Award", error.Message);
        }

        await transaction.RollbackAsync();
    }

    private async Task<string> NewBuyerAsync()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        return fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
    }

    private async Task<int> CreateEligibleCategoryAsync()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var registrationCategory = await db.Set<CategoryEntity>()
            .SingleAsync(category => category.Id == fixture.RegistrationCategoryId);
        var category = new CategoryEntity
        {
            Name = $"BuyerOffer {Guid.NewGuid():N}",
            Code = $"buyer-offer-{Guid.NewGuid():N}",
            ParentId = registrationCategory.ParentId,
            IsActive = true
        };
        db.Set<CategoryEntity>().Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private static SaveBiddingDraft Draft(params BiddingRequestItemInput[] items) => new()
    {
        Title = "Private buyer offer test title",
        DeliveryLocation = "Private buyer offer test address",
        TargetBudget = 50000m,
        Items = items
    };

    private static BiddingRequestItemInput Item(int categoryId, int quantity) => new()
    {
        CategoryId = categoryId,
        ProductName = "Private product name",
        Quantity = quantity,
        Specifications = "Private specifications",
        TargetBudget = 100m
    };

    private async Task<BiddingRequestResponse> PublishAsync(string buyerToken, SaveBiddingDraft draft)
    {
        using var create = await SendAsync(HttpMethod.Post, RequestRoute, buyerToken, draft);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = Assert.IsType<BiddingRequestResponse>(
            await create.Content.ReadFromJsonAsync<BiddingRequestResponse>());
        using var publish = await SendAsync(HttpMethod.Post,
            $"{RequestRoute}/{created.Id}/publish", buyerToken, new { created.RowVersion });
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        return Assert.IsType<BiddingRequestResponse>(
            await publish.Content.ReadFromJsonAsync<BiddingRequestResponse>());
    }

    private async Task<BiddingOfferResponse> SubmitOfferAsync(
        BiddingRequestResponse request, int itemIndex, Guid supplierUserId, decimal unitPrice)
    {
        using var response = await SendAsync(HttpMethod.Post,
            $"/api/supplier/bidding/opportunities/{request.Id}/offers",
            fixture.IssueToken(supplierUserId, UserRoles.Supplier),
            new SubmitBiddingOfferRequest
            {
                Items = [new SubmitBiddingOfferItemRequest
                {
                    BiddingRequestItemId = request.Items[itemIndex].Id,
                    UnitPrice = unitPrice
                }]
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Assert.IsType<BiddingOfferResponse>(
            await response.Content.ReadFromJsonAsync<BiddingOfferResponse>());
    }

    private async Task WithdrawAsync(BiddingOfferResponse offer, Guid supplierUserId)
    {
        using var response = await SendAsync(HttpMethod.Post,
            $"/api/supplier/bidding/offers/{offer.Id}/withdraw",
            fixture.IssueToken(supplierUserId, UserRoles.Supplier),
            new WithdrawBiddingOfferRequest { RowVersion = offer.RowVersion });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task CloseAsync(long requestId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var start = DateTimeOffset.UtcNow.AddHours(-2);
        var end = DateTimeOffset.UtcNow.AddMinutes(-1);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests
            SET StartAtUtc = {start}, EndAtUtc = {end}, PublishedAtUtc = {start}
            WHERE Id = {requestId}
            """);
    }

    private async Task OpenAsync(long requestId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        var end = DateTimeOffset.UtcNow.AddHours(1);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests
            SET PublishedAtUtc = CASE WHEN PublishedAtUtc > {start} THEN {start} ELSE PublishedAtUtc END,
                StartAtUtc = {start}, EndAtUtc = {end}
            WHERE Id = {requestId}
            """);
    }

    private async Task<int> CountOffersAsync(long requestId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.BiddingOffers.CountAsync(offer => offer.BiddingRequestId == requestId);
    }

    private async Task SetOfferCurrencyAsync(long offerId, string currency)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.BiddingOffers SET Currency = {currency} WHERE Id = {offerId}");
    }

    private async Task SetSupplierCollectionEligibleAsync(int supplierId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var attestedAtUtc = DateTimeOffset.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.Suppliers
            SET CollectionAddress = {"Synthetic approved collection point"},
                CollectionDistrict = {"Colombo"},
                CollectionInstructions = {"Use the test collection desk."},
                CollectionDetailsAttestedAtUtc = {attestedAtUtc}
            WHERE Id = {supplierId}
            """);
    }

    private async Task RevokeSessionAsync(string token)
    {
        var sessionId = Guid.Parse(new JwtSecurityTokenHandler().ReadJwtToken(token)
            .Claims.Single(claim => claim.Type == JwtOptions.SessionClaimType).Value);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var session = await db.AuthSessions.SingleAsync(value => value.Id == sessionId);
        session.RevokedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }
}
