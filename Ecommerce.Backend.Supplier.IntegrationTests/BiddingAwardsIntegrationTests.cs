using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.DTOs.Notification;
using Ecommerce_Backend.Application.DTOs.Order;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Notification;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Product = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BiddingAwardsIntegrationTests(SupplierIntegrationFixture fixture) : IClassFixture<SupplierIntegrationFixture>
{
    private const string BuyerRequests = "/api/buyer/bidding/requests";
    private const string Admin = "/api/admin/bidding";
    private const string Inbox = "/api/notifications";

    [Fact]
    public async Task ConcurrentMultiSupplierAwardCreatesOneOrderPerWinnerAndPreservesEachNegotiatedPrice()
    {
        var buyer = await Buyer();
        var foreign = await Buyer();
        var first = await Supplier();
        var second = await Supplier();
        var loser = await Supplier();
        var productA = await NewProduct(first.Id);
        var productB = await NewProduct(second.Id);
        var productC = await NewProduct(loser.Id);
        var request = await Publish(buyer.Token, 3);
        var a = await Quote(first.Token, request.Id,
            [Offer(request.Items[0], productA, 8), Offer(request.Items[1], productA, 11)]);
        var b = await Quote(second.Token, request.Id, [Offer(request.Items[2], productB, 15)]);
        await Quote(loser.Token, request.Id, [Offer(request.Items[2], productC, 18)]);
        var closed = await Close(request.Id, buyer.Token);
        var input = Selection(closed, a, b);
        var path = $"{BuyerRequests}/{request.Id}/award";
        var awardWindow = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{BuyerRequests}/{request.Id}/lifecycle", buyer.Token);
        Assert.True(awardWindow.FutureActions.AwardSubmissionAvailable);
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Post, path, null, input);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Post, path, first.Token, input);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Post, path, fixture.AdminAccessToken, input);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Post, path, foreign.Token, input);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path, buyer.Token);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, path, buyer.Token, input with { Allocations = [input.Allocations[0]] });
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, path, buyer.Token,
            input with { Allocations = [input.Allocations[0], input.Allocations[0], input.Allocations[2]] });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, buyer.Token,
            input with { RequestRowVersion = new byte[8] });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, buyer.Token, input with
        {
            Allocations = [input.Allocations[0] with { LatestRevisionNumber = 2 }, input.Allocations[1], input.Allocations[2]]
        });

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(product => product.Id == productA)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Price, 999m));
        var responses = await Task.WhenAll(Send(HttpMethod.Post, path, buyer.Token, input), Send(HttpMethod.Post, path, buyer.Token, input));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var awards = await Task.WhenAll(responses.Select(response => response.Content.ReadFromJsonAsync<BiddingAwardResponse>()));
        Assert.All(awards, value => Assert.Equal(awards[0]!.AwardId, value!.AwardId));
        var award = Assert.IsType<BiddingAwardResponse>(awards[0]);
        var recovered = await Read<BiddingAwardResponse>(HttpStatusCode.Created, HttpMethod.Post, path, buyer.Token, input);
        Assert.Equal(award.AwardId, recovered.AwardId);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, buyer.Token, input with { OperationId = Guid.NewGuid() });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, buyer.Token, input with { PaymentMethod = PaymentMethod.OnlinePaymentAndCollect });
        Assert.Equal(68m, award.MerchandiseTotal);
        Assert.Equal(2, award.Suppliers.Count);
        Assert.Equal(new[] { 8m, 11m }, award.Suppliers.Single(group => group.SupplierId == first.Id).Items.Select(line => line.UnitPrice));
        Assert.Equal(6, await Stock(db, productA));
        Assert.Equal(8, await Stock(db, productB));
        Assert.Equal(10, await Stock(db, productC));
        Assert.Single(await db.BiddingAwards.Where(row => row.BiddingRequestId == request.Id).ToArrayAsync());
        var receipt = await db.BiddingOperationReceipts.SingleAsync(row => row.OperationId == input.OperationId);
        Assert.Equal(award.AwardId, receipt.AwardId);
        Assert.Equal(request.Id, receipt.BiddingRequestId);
        await BiddingReceiptAssertions.Verify(fixture, input.OperationId, request.Id, "award", buyer.Token);
        var historical = await Read<BiddingAwardResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer.Token);
        Assert.Equal(award.AwardId, historical.AwardId);
        Assert.Equal(award.MerchandiseTotal, historical.MerchandiseTotal);
        var historicalV2 = await Read<BiddingAwardResponseV2>(HttpStatusCode.OK, HttpMethod.Get,
            $"{BuyerRequests}/v2/{request.Id}/award", buyer.Token);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), historicalV2.BiddingRequestId);
        Assert.Equal(award.AwardId, historicalV2.AwardId);
        Assert.All(historicalV2.Suppliers.SelectMany(supplier => supplier.Items), line =>
        {
            Assert.Contains(line.BiddingRequestItemId, request.Items.Select(item => item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Matches("^[1-9][0-9]*$", line.SupplierBidId);
            Assert.Matches("^[1-9][0-9]*$", line.SupplierBidItemId);
        });
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path, foreign.Token);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{BuyerRequests}/{request.Id}/orders", foreign.Token);
        var orders = await Read<BiddingGeneratedOrders>(HttpStatusCode.OK, HttpMethod.Get, $"{BuyerRequests}/{request.Id}/orders", buyer.Token);
        Assert.Equal(2, orders.Orders.Count);
        var ordersV2 = await Read<BiddingGeneratedOrdersV2>(HttpStatusCode.OK, HttpMethod.Get, $"{BuyerRequests}/v2/{request.Id}/orders", buyer.Token);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), ordersV2.BiddingRequestId);
        Assert.Equal(orders.AwardId, ordersV2.AwardId);
        Assert.Equal(2, ordersV2.Orders.Count);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{BuyerRequests}/v2/{request.Id}/orders", foreign.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, $"{BuyerRequests}/v2/{request.Id}/orders", first.Token);
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, $"{BuyerRequests}/v2/{request.Id}/orders", null);
        var firstOrder = orders.Orders.Single(order => order.SupplierId == first.Id);
        Assert.Equal(38m, firstOrder.Total);
        Assert.Equal(new[] { 8m, 11m }, firstOrder.Items.Select(line => line.UnitPrice));
        var supplierDetails = await Read<SupplierOrderDetailsResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"/api/supplier/orders/{firstOrder.OrderId:D}", first.Token);
        Assert.Equal(firstOrder.OrderId, supplierDetails.OrderId);
        Assert.Equal(new[] { 8m, 11m }, supplierDetails.Items.Select(item => item.UnitPrice));
        Assert.Equal(PaymentStatus.Unpaid, supplierDetails.Payment!.Status);
        Assert.DoesNotContain("Buyer", System.Text.Json.JsonSerializer.Serialize(supplierDetails), StringComparison.OrdinalIgnoreCase);
        using (var rawDetails = await Send(HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", first.Token))
        {
            Assert.Equal(HttpStatusCode.OK, rawDetails.StatusCode);
            var body = await rawDetails.Content.ReadAsStringAsync();
            Assert.DoesNotContain("buyer", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("reference", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("email", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("phone", body, StringComparison.OrdinalIgnoreCase);
        }
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", buyer.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", fixture.AdminAccessToken);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"/api/supplier/orders/{Guid.NewGuid():D}", first.Token);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, $"/api/supplier/orders/{Guid.Empty:D}", first.Token);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, "/api/supplier/orders/not-a-guid", first.Token);
        await db.Suppliers.Where(supplier => supplier.Id == first.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(supplier => supplier.ApprovalStatus, SupplierApprovalStatus.Pending));
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", first.Token);
        await db.Suppliers.Where(supplier => supplier.Id == first.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(supplier => supplier.ApprovalStatus, SupplierApprovalStatus.Approved));
        await db.Users.Where(user => user.Id == first.UserId)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.IsActive, false));
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", first.Token);
        await db.Users.Where(user => user.Id == first.UserId)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.IsActive, true));
        await db.AuthSessions.Where(session => session.UserId == first.UserId)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAtUtc, DateTime.UtcNow));
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", first.Token);
        first.Token = fixture.IssueToken(first.UserId, UserRoles.Supplier);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", second.Token);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"/api/supplier/orders/{firstOrder.OrderId:D}", loser.Token);
        Assert.All(orders.Orders, order => Assert.Equal(PaymentStatus.Unpaid, order.Payment!.Status));
        await Expect(HttpStatusCode.OK, HttpMethod.Post, $"/api/supplier/orders/{firstOrder.OrderId}/payment/confirm", first.Token,
            new { fundsReceived = true, receivedAmount = 38m });
        var afterPayment = await Read<BiddingGeneratedOrders>(HttpStatusCode.OK, HttpMethod.Get,
            $"{BuyerRequests}/{request.Id}/orders", buyer.Token);
        Assert.Equal(PaymentStatus.Paid, afterPayment.Orders.Single(order => order.OrderId == firstOrder.OrderId).Payment!.Status);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{BuyerRequests}/{request.Id}/cancel", buyer.Token,
            new { operationId = Guid.NewGuid(), rowVersion = (await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Get,
                $"{BuyerRequests}/{request.Id}", buyer.Token)).RowVersion, reason = "Late cancellation" });
        var replayedAfterHandover = await Read<BiddingAwardResponse>(HttpStatusCode.Created, HttpMethod.Post, path, buyer.Token, input);
        Assert.Equal(award.AwardId, replayedAfterHandover.AwardId);
        Assert.Equal(6, await Stock(db, productA));

        var lifecycle = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{BuyerRequests}/{request.Id}/lifecycle", buyer.Token);
        Assert.Equal(BiddingRequestStatus.Awarded, lifecycle.Status);
        Assert.Equal(award.AwardedAtUtc, lifecycle.Timestamps.AwardedAtUtc);
        Assert.False(lifecycle.FutureActions.AwardSubmissionAvailable);
        var timeline = await Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{BuyerRequests}/{request.Id}/timeline", buyer.Token);
        var awarded = Assert.Single(timeline.HistoricalEvents, row => row.EventType == BiddingTimelineEventType.AwardConfirmed);
        Assert.Equal(BiddingTimelineEventSource.Persisted, awarded.EventSource);
        Assert.Equal(award.AwardedAtUtc, awarded.OccurredAtUtc);
        Assert.Equal(award.Suppliers.Select(group => group.OrderId), awarded.GeneratedOrderIds!);
        Assert.Contains(timeline.HistoricalEvents, row => row.EventType == BiddingTimelineEventType.BiddingClosed &&
            row.EventSource == BiddingTimelineEventSource.Derived);
        var details = await Read<AdminBiddingRequestDetails>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Admin}/requests/{request.Id}", fixture.AdminAccessToken);
        Assert.Equal(award.AwardId, details.Award!.AwardId);
        Assert.Equal(3, details.RequestedItems.Count);
        var detailsV2 = await Read<AdminBiddingRequestDetailsV2>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Admin}/v2/requests/{request.Id}", fixture.AdminAccessToken);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), detailsV2.Lifecycle.BiddingRequestId);
        Assert.All(detailsV2.RequestedItems, item => Assert.Matches("^[1-9][0-9]*$", item.Id));
        Assert.All(detailsV2.Quotations, quotation => Assert.Matches("^[1-9][0-9]*$", quotation.Id));
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), detailsV2.Award!.BiddingRequestId);
        Assert.All(detailsV2.Award.Suppliers.SelectMany(supplier => supplier.Items), line =>
        {
            Assert.Matches("^[1-9][0-9]*$", line.BiddingRequestItemId);
            Assert.Matches("^[1-9][0-9]*$", line.SupplierBidId);
            Assert.Matches("^[1-9][0-9]*$", line.SupplierBidItemId);
        });
        var auditV2 = await Read<BiddingTimelineResponseV2>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Admin}/v2/requests/{request.Id}/audit-history?pageSize=100", fixture.AdminAccessToken);
        Assert.Equal(request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), auditV2.BiddingRequestId);
        Assert.All(auditV2.HistoricalEvents.Where(row => row.QuotationId is not null), row =>
            Assert.Matches("^[1-9][0-9]*$", row.QuotationId!));
        var dateFilter = $"createdFromUtc={Uri.EscapeDataString(request.CreatedAtUtc.ToString("O"))}" +
            $"&createdBeforeUtc={Uri.EscapeDataString(request.CreatedAtUtc.AddTicks(1).ToString("O"))}";
        var dashboard = await Read<AdminBiddingDashboard>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Admin}/dashboard?{dateFilter}", fixture.AdminAccessToken);
        Assert.Equal(1, dashboard.Awarded);
        Assert.Equal(2, dashboard.GeneratedOrders);
        Assert.Equal(68m, Assert.Single(dashboard.AwardedMerchandiseTotals).Total);

        var winnerInbox = await Read<NotificationListResponse>(HttpStatusCode.OK, HttpMethod.Get,
            Inbox + "?biddingOnly=true", first.Token);
        var outcome = Assert.Single(winnerInbox.Items, row => row.Title == "Bidding outcome available");
        Assert.Equal("One or more of your offers were selected.", outcome.Message);
        Assert.Contains(winnerInbox.Items, item => item.Title == "New bidding order received");
        var loserInbox = await Read<NotificationListResponse>(HttpStatusCode.OK, HttpMethod.Get,
            Inbox + "?biddingOnly=true", loser.Token);
        Assert.Equal("Your quotation was not selected.", Assert.Single(loserInbox.Items).Message);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Put, $"{Inbox}/{outcome.Id}/read", loser.Token);
        await Expect(HttpStatusCode.NoContent, HttpMethod.Put, $"{Inbox}/{outcome.Id}/read", first.Token);
        var read = await Read<NotificationListResponse>(HttpStatusCode.OK, HttpMethod.Get, Inbox + "?read=read", first.Token);
        var timestamp = Assert.Single(read.Items, row => row.Id == outcome.Id).ReadAtUtc;
        await Expect(HttpStatusCode.NoContent, HttpMethod.Put, $"{Inbox}/{outcome.Id}/read", first.Token);
        read = await Read<NotificationListResponse>(HttpStatusCode.OK, HttpMethod.Get, Inbox + "?read=read", first.Token);
        Assert.Equal(timestamp, Assert.Single(read.Items, row => row.Id == outcome.Id).ReadAtUtc);
        Assert.Equal(1, await db.Notifications.CountAsync(row => row.RecipientUserId == loser.UserId &&
            row.RelatedEntityId == request.Id.ToString() && row.NotificationType == NotificationType.BiddingUpdate));
        var immutable = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.BiddingAwards SET MerchandiseTotal = MerchandiseTotal + 1 WHERE Id = {award.AwardId}"));
        Assert.Equal(51004, immutable.Number);
        var migrations = await db.Database.GetAppliedMigrationsAsync();
        var previous = migrations.Single(name => name.EndsWith("_AddBiddingExtensions", StringComparison.Ordinal));
        var protectedRollback = await Assert.ThrowsAsync<SqlException>(() => db.GetService<IMigrator>().MigrateAsync(previous));
        Assert.Equal(51005, protectedRollback.Number);

        await Expect(HttpStatusCode.OK, HttpMethod.Post, "/api/cart/items", buyer.Token, new { productId = productA, quantity = 1 });
        var checkoutKey = Guid.NewGuid().ToString("D");
        var direct = await Checkout();
        var retried = await Checkout();
        Assert.Equal(999m, direct.Total);
        Assert.Equal(Assert.Single(direct.Orders).OrderId, Assert.Single(retried.Orders).OrderId);
        Assert.Equal(5, await Stock(db, productA));
        var linked = await Read<BiddingGeneratedOrders>(HttpStatusCode.OK, HttpMethod.Get, $"{BuyerRequests}/{request.Id}/orders", buyer.Token);
        Assert.Equal(2, linked.Orders.Count);

        async Task<CheckoutResponse> Checkout()
        {
            using var requestMessage = new HttpRequestMessage(HttpMethod.Post, "/api/checkout");
            requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", buyer.Token);
            requestMessage.Headers.Add("Idempotency-Key", checkoutKey);
            requestMessage.Content = JsonContent.Create(new { paymentMethod = PaymentMethod.PayOnCollection });
            using var response = await fixture.Client.SendAsync(requestMessage);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return Assert.IsType<CheckoutResponse>(await response.Content.ReadFromJsonAsync<CheckoutResponse>());
        }
    }

    [Fact]
    public async Task InvalidAllocationsAndAggregateStockFailureLeaveOrdersAndStockUnchanged()
    {
        var buyer = await Buyer();
        var supplier = await Supplier();
        var earlyProduct = await NewProduct(supplier.Id);
        var repeatedProduct = await NewProduct(supplier.Id);
        var request = await Publish(buyer.Token, 3);
        var bid = await Quote(supplier.Token, request.Id, [Offer(request.Items[0], earlyProduct, 3),
            Offer(request.Items[1], repeatedProduct, 4), Offer(request.Items[2], repeatedProduct, 5)]);
        var closed = await Close(request.Id, buyer.Token);
        var input = Selection(closed, bid);
        var path = $"{BuyerRequests}/{request.Id}/award";
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(product => product.Id == repeatedProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 3));
        var ordersBefore = await db.Orders.CountAsync();
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, buyer.Token, input);
        Assert.Equal(10, await Stock(db, earlyProduct));
        Assert.Equal(3, await Stock(db, repeatedProduct));
        Assert.Equal(ordersBefore, await db.Orders.CountAsync());
        Assert.False(await db.BiddingAwards.AnyAsync(row => row.BiddingRequestId == request.Id));
        Assert.Equal(closed.RowVersion, await db.BiddingRequests.Where(row => row.Id == request.Id)
            .Select(row => row.RowVersion).SingleAsync());

        await db.Set<Product>().Where(product => product.Id == repeatedProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 10).SetProperty(row => row.Status, ProductStatus.Deactivated));
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, buyer.Token, input);
        await db.Set<Product>().Where(product => product.Id == repeatedProduct)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Status, ProductStatus.Published));
        await db.Users.Where(row => row.Id == supplier.UserId)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.IsActive, false));
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, buyer.Token, input);
        await db.Users.Where(row => row.Id == supplier.UserId)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.IsActive, true));
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, path, buyer.Token, input with
        {
            Allocations = [input.Allocations[0] with { QuotationRowVersion = new byte[8] }, .. input.Allocations.Skip(1)]
        });
        var award = await Read<BiddingAwardResponse>(HttpStatusCode.Created, HttpMethod.Post, path, buyer.Token, input);
        Assert.Single(award.Suppliers);
        Assert.Equal(8, await Stock(db, earlyProduct));
        Assert.Equal(6, await Stock(db, repeatedProduct));
    }

    [Fact]
    public async Task CompetingRequestsCannotOversellAndWithdrawnQuotationsCannotWin()
    {
        var first = await Buyer();
        var second = await Buyer();
        var supplier = await Supplier();
        var withdrawnSupplier = await Supplier();
        var product = await NewProduct(supplier.Id);
        var withdrawnProduct = await NewProduct(withdrawnSupplier.Id);
        var a = await Publish(first.Token, 1);
        var b = await Publish(second.Token, 1);
        var bidA = await Quote(supplier.Token, a.Id, [Offer(a.Items[0], product, 11)]);
        var bidB = await Quote(supplier.Token, b.Id, [Offer(b.Items[0], product, 10)]);
        var withdrawn = await Quote(withdrawnSupplier.Token, a.Id, [Offer(a.Items[0], withdrawnProduct, 9)]);
        await Expect(HttpStatusCode.OK, HttpMethod.Post, $"/api/supplier/bidding/bids/{withdrawn.Id}/withdraw",
            withdrawnSupplier.Token, new { operationId = Guid.NewGuid(), withdrawn.RowVersion, reason = "Unavailable" });
        a = await Close(a.Id, first.Token);
        b = await Close(b.Id, second.Token);
        var firstPath = $"{BuyerRequests}/{a.Id}/award";
        var secondPath = $"{BuyerRequests}/{b.Id}/award";
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, firstPath, first.Token, Selection(a, withdrawn));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Set<Product>().Where(row => row.Id == product)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.StockQuantity, 2));
        var results = await Task.WhenAll(Send(HttpMethod.Post, firstPath, first.Token, Selection(a, bidA)),
            Send(HttpMethod.Post, secondPath, second.Token, Selection(b, bidB)));
        using var created = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Created);
        using var conflict = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(0, await Stock(db, product));
        Assert.Single(await db.BiddingAwards.Where(row => row.BiddingRequestId == a.Id || row.BiddingRequestId == b.Id)
            .ToArrayAsync());
    }

    [Fact]
    public async Task LifecycleUsesPinnedDeadlineAndWorkerIsIdempotentUnderConcurrentRuns()
    {
        var buyer = await Buyer();
        var request = await Publish(buyer.Token, 1);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var end = request.EndAtUtc!.Value;
        var policy = await db.ReverseBiddingSettingsVersions.SingleAsync(row => row.Id == request.SettingsVersionId);
        Assert.True(policy.EnableDeadlineReminders);
        const string settingsPath = Admin + "/settings";
        var admin = fixture.AdminAccessToken;
        var currentPolicy = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Get, settingsPath, admin);
        var replacement = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Put, settingsPath, admin,
            new UpdateBiddingSettingsRequest { ExpectedCurrentVersionId = currentPolicy.Id, ChangeReason = "Test pinned policy",
                Settings = currentPolicy.Settings with { AwardWindowMinutes = 5, EnableDeadlineReminders = false, ReminderBeforeMinutes = 0 } });
        try
        {
            await AssertPinnedSchedule();
        }
        finally
        {
            await Expect(HttpStatusCode.OK, HttpMethod.Put, settingsPath, admin,
                new UpdateBiddingSettingsRequest { ExpectedCurrentVersionId = replacement.Id, ChangeReason = "Restore policy",
                    Settings = currentPolicy.Settings });
        }

        async Task AssertPinnedSchedule()
        {
            var reminder = end.AddMinutes(-policy.ReminderBeforeMinutes);
            await RunWorker(request.Id, reminder.AddTicks(-1));
            Assert.Equal(0, await Count("reminder:"));
            await Task.WhenAll(RunWorker(request.Id, reminder), RunWorker(request.Id, reminder));
            Assert.Equal(1, await Count("reminder:"));
            await RunWorker(request.Id, end);
            Assert.Equal(1, await Count(":closed"));
            var deadline = end.AddMinutes(policy.AwardWindowMinutes);
            await RunWorker(request.Id, deadline.AddTicks(-1));
            Assert.Null(await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.ExpiredAtUtc).SingleAsync());
            await Task.WhenAll(RunWorker(request.Id, deadline), RunWorker(request.Id, deadline));
            Assert.Equal(deadline, await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.ExpiredAtUtc).SingleAsync());
            Assert.Equal(1, await Count(":expired"));
            Assert.Equal(1, await Count(":opened"));
        }

        Task<int> Count(string marker) => db.Notifications.CountAsync(row =>
            row.RecipientUserId == buyer.UserId && row.RelatedEntityId == request.Id.ToString() && row.EventKey.Contains(marker));
    }

    [Fact]
    public async Task AwardAtCloseCommitsAndExpirationCannotOverwriteIt()
    {
        var buyer = await Buyer();
        var supplier = await Supplier();
        var product = await NewProduct(supplier.Id);
        var request = await Publish(buyer.Token, 1);
        var bid = await Quote(supplier.Token, request.Id, [Offer(request.Items[0], product, 7)]);
        var input = Selection(request, bid);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var buyerId = await db.Buyers.Where(row => row.ApplicationUserId == buyer.UserId).Select(row => row.Id).SingleAsync();
        var version = await db.Users.Where(row => row.Id == buyer.UserId).Select(row => row.TokenVersion).SingleAsync();
        var account = new AuthenticatedJwtAccount(buyer.UserId, version);
        var window = await db.ReverseBiddingSettingsVersions.Where(row => row.Id == request.SettingsVersionId)
            .Select(row => row.AwardWindowMinutes).SingleAsync();
        var end = request.EndAtUtc!.Value;
        var deadline = end.AddMinutes(window);
        var ordersBefore = await db.Orders.CountAsync();
        var paymentsBefore = await db.Payments.CountAsync();
        var inboxBefore = await db.Notifications.CountAsync();
        Assert.Equal(BiddingRequestOutcome.Conflict, (await AwardAt(new FixedClock(end.AddTicks(-1)))).Outcome);
        Assert.Equal(BiddingRequestOutcome.Conflict, (await AwardAt(new FixedClock(deadline))).Outcome);
        Assert.Equal(BiddingRequestOutcome.Conflict, (await AwardAt(new CommitClock(end, deadline))).Outcome);
        Assert.Equal(10, await Stock(db, product));
        Assert.False(await db.BiddingAwards.AnyAsync(row => row.BiddingRequestId == request.Id));
        Assert.Equal(ordersBefore, await db.Orders.CountAsync());
        Assert.Equal(paymentsBefore, await db.Payments.CountAsync());
        Assert.Equal(inboxBefore, await db.Notifications.CountAsync());
        Assert.Equal(request.RowVersion, await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.RowVersion).SingleAsync());
        var awarded = await AwardAt(new FixedClock(end));
        Assert.Equal(BiddingRequestOutcome.Success, awarded.Outcome);
        Assert.Equal(end, awarded.Award!.AwardedAtUtc);
        await Task.WhenAll(RunWorker(request.Id, deadline), RunWorker(request.Id, deadline));
        Assert.Equal(BiddingRequestStatus.Awarded, await db.BiddingRequests.Where(row => row.Id == request.Id)
            .Select(row => row.Status).SingleAsync());

        var competing = await Publish(buyer.Token, 1);
        var competingBid = await Quote(supplier.Token, competing.Id, [Offer(competing.Items[0], product, 9)]);
        var competingDeadline = competing.EndAtUtc!.Value.AddMinutes(window);
        var competingAward = AwardAt(new FixedClock(competingDeadline.AddTicks(-1)), competing.Id, Selection(competing, competingBid));
        await Task.WhenAll(competingAward, RunWorker(competing.Id, competingDeadline));
        var race = await competingAward;
        var stored = await db.BiddingRequests.AsNoTracking().SingleAsync(row => row.Id == competing.Id);
        if (race.Outcome == BiddingRequestOutcome.Success)
        {
            Assert.Equal(BiddingRequestStatus.Awarded, stored.Status);
            Assert.Null(stored.ExpiredAtUtc);
            Assert.Equal(6, await Stock(db, product));
        }
        else
        {
            Assert.Equal(BiddingRequestOutcome.Conflict, race.Outcome);
            Assert.Equal(BiddingRequestStatus.Expired, stored.Status);
            Assert.Equal(competingDeadline, stored.ExpiredAtUtc);
            Assert.Equal(8, await Stock(db, product));
        }

        async Task<BiddingAwardResult> AwardAt(TimeProvider clock, long? requestId = null, ConfirmBiddingAward? selection = null)
        {
            await using var read = fixture.Services.CreateAsyncScope();
            var service = ActivatorUtilities.CreateInstance<BiddingRequestService>(read.ServiceProvider, clock);
            return await service.AwardAsync(buyerId, requestId ?? request.Id, selection ?? input, account, default);
        }
    }

    [Fact]
    public async Task AdminMonitoringFiltersEfficientlyAndKeepsBuyerAndSupplierPrivateDataOut()
    {
        var buyer = await Buyer();
        var request = await Publish(buyer.Token, 1);
        var admin = fixture.AdminAccessToken;
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, Admin + "/requests", buyer.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, $"{Admin}/requests/{request.Id}", buyer.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, $"{Admin}/requests/{request.Id}/audit-history", buyer.Token);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, Admin + "/dashboard", buyer.Token);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, Admin + "/requests?pageSize=101", admin);
        var list = await Read<AdminBiddingRequestPage>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Admin}/requests?requestId={request.Id}&status=Open&pageSize=1&search=Award", admin);
        Assert.Equal(1, list.TotalCount);
        Assert.Equal(request.Id, Assert.Single(list.Requests).Id);
        var pageTwo = await Read<AdminBiddingRequestPage>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Admin}/requests?requestId={request.Id}&pageSize=1&page=2", admin);
        Assert.Empty(pageTwo.Requests);
        var dashboard = await Read<AdminBiddingDashboard>(HttpStatusCode.OK, HttpMethod.Get, Admin + "/dashboard", admin);
        Assert.True(dashboard.Open > 0);
        Assert.Equal(dashboard.TotalRequests, dashboard.Draft + dashboard.Scheduled + dashboard.Open + dashboard.Closed +
            dashboard.Cancelled + dashboard.Awarded + dashboard.Expired);
        using var response = await Send(HttpMethod.Get, $"{Admin}/requests/{request.Id}", admin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        foreach (var field in new[] { "applicationUserId", "ownerNic", "password", "phone", "email", "snapshot" })
            Assert.DoesNotContain(field, body, StringComparison.OrdinalIgnoreCase);
        var audit = await Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Admin}/requests/{request.Id}/audit-history?pageSize=2", admin);
        Assert.Equal(new[] { BiddingTimelineEventType.RequestCreated, BiddingTimelineEventType.RequestPublished },
            audit.HistoricalEvents.Select(row => row.EventType));
        Assert.All(audit.HistoricalEvents, row => Assert.Equal(BiddingTimelineEventSource.Persisted, row.EventSource));
    }

    private async Task RunWorker(long requestId, DateTimeOffset now)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await ActivatorUtilities.CreateInstance<BiddingLifecycleProcessor>(scope.ServiceProvider, new FixedClock(now))
            .ProcessAsync(requestId, default);
    }

    private sealed class FixedClock(DateTimeOffset time) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => time;
    }

    private sealed class CommitClock(DateTimeOffset initial, DateTimeOffset commit) : TimeProvider
    {
        private int _reads;
        public override DateTimeOffset GetUtcNow() => ++_reads >= 4 ? commit : initial;
    }

    private async Task<(Guid UserId, string Token)> Buyer()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        return (buyer.UserId, fixture.IssueToken(buyer.UserId, UserRoles.Buyer));
    }

    private async Task<(int Id, Guid UserId, string Token)> Supplier()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, categoryIds: [fixture.RegistrationCategoryId]);
        return (supplier.SupplierId, supplier.UserId, fixture.IssueToken(supplier.UserId, UserRoles.Supplier));
    }

    private async Task<int> NewProduct(int supplierId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new Product { SupplierId = supplierId, CategoryId = fixture.RegistrationCategoryId, Name = "Award test keyboard",
            Price = 50m, Description = "Test inventory", StockQuantity = 10, CreatedAt = DateTime.UtcNow };
        db.Add(product);
        db.Entry(product).Property(nameof(Product.Status)).CurrentValue = ProductStatus.Published;
        await db.SaveChangesAsync();
        return product.Id;
    }

    private async Task<BiddingRequestResponse> Publish(string buyer, int itemCount)
    {
        var draft = await Read<BiddingRequestResponse>(HttpStatusCode.Created, HttpMethod.Post, BuyerRequests, buyer,
            new SaveBiddingDraft { Title = "Award integration test", DeliveryLocation = "Colombo", Items = Enumerable.Range(1, itemCount)
                .Select(number => new BiddingRequestItemInput { CategoryId = fixture.RegistrationCategoryId,
                    ProductName = $"Requirement {number}", Quantity = 2, Specifications = "USB" }).ToArray() });
        return await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post, $"{BuyerRequests}/{draft.Id}/publish", buyer,
            new { operationId = Guid.NewGuid(), draft.RowVersion });
    }

    private async Task<BiddingRequestResponse> Close(long id, string buyer)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @now datetimeoffset = SYSUTCDATETIME();
            UPDATE dbo.BiddingRequests SET PublishedAtUtc = DATEADD(minute, -2, @now),
                StartAtUtc = DATEADD(minute, -2, @now), EndAtUtc = DATEADD(minute, -1, @now)
            WHERE Id = {id}
            """);
        return await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Get, $"{BuyerRequests}/{id}", buyer);
    }

    private Task<SupplierBidResponse> Quote(string supplier, long id, SupplierBidItemInput[] items) =>
        Read<SupplierBidResponse>(HttpStatusCode.Created, HttpMethod.Post, $"/api/supplier/bidding/requests/{id}/bids", supplier,
            new SaveSupplierBid { OperationId = Guid.NewGuid(), Items = items });

    private static SupplierBidItemInput Offer(BiddingRequestItemResponse item, int product, decimal price) =>
        new() { BiddingRequestItemId = item.Id, ProductId = product, Quantity = item.Quantity, UnitPrice = price,
            WarrantyMonths = 12, DeliveryDays = 5 };

    private static ConfirmBiddingAward Selection(BiddingRequestResponse request, params SupplierBidResponse[] bids) =>
        new() { OperationId = Guid.NewGuid(), RequestRowVersion = request.RowVersion, PaymentMethod = PaymentMethod.PayOnCollection,
            Allocations = bids.SelectMany(bid => bid.Items.Select(item => new BiddingAwardSelection
            {
                BiddingRequestItemId = item.BiddingRequestItemId, SupplierBidItemId = item.Id, SupplierBidId = bid.Id,
                LatestRevisionNumber = bid.RevisionNumber, QuotationRowVersion = bid.RowVersion
            })).ToArray() };

    private static Task<int> Stock(ApplicationDbContext db, int id) =>
        db.Set<Product>().Where(row => row.Id == id).Select(row => row.StockQuantity).SingleAsync();

    private async Task<T> Read<T>(HttpStatusCode expected, HttpMethod method, string path, string token, object? body = null)
    {
        using var response = await Send(method, path, token, body);
        Assert.True(response.StatusCode == expected, $"{method} {path}: expected {expected}, got {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }

    private async Task Expect(HttpStatusCode expected, HttpMethod method, string path, string? token, object? body = null)
    {
        using var response = await Send(method, path, token, body);
        Assert.True(response.StatusCode == expected, $"{method} {path}: expected {expected}, got {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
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
