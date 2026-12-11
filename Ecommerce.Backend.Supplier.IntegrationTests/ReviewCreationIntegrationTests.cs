using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductReviewsIntegrationTests
{
    [Fact]
    public async Task DiscoveryReturnsOnlyOwnedDurableReceiptsForTheRequestedOrderItem()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var other = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var createOperation = Guid.NewGuid();
        using (var create = new HttpRequestMessage(HttpMethod.Post, $"/api/orders/{order}/review"))
        {
            create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", buyer.Token);
            create.Headers.Add("Review-Operation-Id", createOperation.ToString("D"));
            create.Content = JsonContent.Create(new { productId = product.Id, rating = 5, comment = "synthetic" });
            using var response = await fixture.Client.SendAsync(create);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        var receipt = await db.ReviewOperationReceipts.AsNoTracking().SingleAsync(row => row.OperationId == createOperation);
        var updateOperation = Guid.NewGuid();
        using (var update = new HttpRequestMessage(HttpMethod.Put, $"/api/reviews/{receipt.ReviewId}"))
        {
            update.Headers.Authorization = new AuthenticationHeaderValue("Bearer", buyer.Token);
            update.Headers.Add("Review-Operation-Id", updateOperation.ToString("D"));
            update.Headers.TryAddWithoutValidation("If-Match", $"\"review-{receipt.VersionTicks!.Value}\"");
            update.Content = JsonContent.Create(new { rating = 4, comment = "updated synthetic" });
            using var response = await fixture.Client.SendAsync(update);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        async Task<HttpResponseMessage> Discover(string token, string query) {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/review-operations{query}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await fixture.Client.SendAsync(request);
        }
        using var found = await Discover(buyer.Token, $"?orderId={order:D}&productId={product.Id}");
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        using var json = JsonDocument.Parse(await found.Content.ReadAsStringAsync());
        var latest = json.RootElement.GetProperty("items").EnumerateArray().First();
        Assert.Equal(updateOperation.ToString("D"), latest.GetProperty("operationId").GetString());
        Assert.Equal("update", latest.GetProperty("action").GetString());
        Assert.Equal(order, latest.GetProperty("orderId").GetGuid());
        Assert.Equal(product.Id, latest.GetProperty("productId").GetInt32());
        Assert.Equal(receipt.ReviewId.ToString(), latest.GetProperty("reviewId").GetString());
        using var foreignOrder = await Discover(other.Token, $"?orderId={order:D}&productId={product.Id}");
        using var missingOrder = await Discover(buyer.Token, $"?orderId={Guid.NewGuid():D}&productId={product.Id}");
        using var missingQuery = await Discover(buyer.Token, "");
        Assert.Equal(HttpStatusCode.NotFound, foreignOrder.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingOrder.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingQuery.StatusCode);
    }

    [Fact]
    public async Task CreationReceiptSerializesDuplicatesAndRejectsConflictingReuse()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(scope.ServiceProvider);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var operation = Guid.NewGuid();
        async Task<HttpResponseMessage> Send(int rating)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/orders/{order}/review");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", buyer.Token);
            request.Headers.Add("Review-Operation-Id", operation.ToString("D"));
            request.Content = JsonContent.Create(new { productId = product.Id, rating, comment = "synthetic" });
            return await fixture.Client.SendAsync(request);
        }
        var responses = await Task.WhenAll(Send(5), Send(5));
        using var first = responses[0];
        using var second = responses[1];
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        var duplicate = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertConflictAsync(duplicate, "ReviewOperationCommitted");
        using var conflict = await Send(4);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var receipt = await db.ReviewOperationReceipts.AsNoTracking().SingleAsync(row => row.OperationId == operation);
        Assert.Equal(buyer.UserId, receipt.BuyerUserId);
        Assert.Equal("create", receipt.Action);
        Assert.Equal(receipt.ReviewId, (await db.Reviews.AsNoTracking().SingleAsync(row => row.OrderId == order)).Id);
        async Task<HttpResponseMessage> Lookup(string key, string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/review-operations/{key}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await fixture.Client.SendAsync(request);
        }
        using var found = await Lookup(operation.ToString("D"), buyer.Token);
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        using var json = JsonDocument.Parse(await found.Content.ReadAsStringAsync());
        Assert.Equal("committed", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(receipt.ReviewId.ToString(), json.RootElement.GetProperty("reviewId").GetString());
        var other = await CreateReviewBuyerAsync(scope.ServiceProvider);
        using var foreign = await Lookup(operation.ToString("D"), other.Token);
        using var missing = await Lookup(Guid.NewGuid().ToString("D"), buyer.Token);
        using var invalid = await Lookup("invalid", buyer.Token);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var updateId = Guid.NewGuid();
        async Task<HttpResponseMessage> Change(HttpMethod method, Guid key, long version, int rating = 4)
        {
            using var request = new HttpRequestMessage(method, $"/api/reviews/{receipt.ReviewId}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", buyer.Token);
            request.Headers.Add("Review-Operation-Id", key.ToString("D"));
            request.Headers.TryAddWithoutValidation("If-Match", $"\"review-{version}\"");
            if (method == HttpMethod.Put) request.Content = JsonContent.Create(new { rating, comment = "updated synthetic" });
            return await fixture.Client.SendAsync(request);
        }
        var initialVersion = receipt.VersionTicks!.Value;
        var rejectedUpdate = Guid.NewGuid();
        var rejectedDelete = Guid.NewGuid();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.__TestRejectReviewReceipt
            (
                OperationId uniqueidentifier NOT NULL PRIMARY KEY
            );
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.__TestRejectReviewReceipt (OperationId)
            VALUES ({rejectedUpdate}), ({rejectedDelete});
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER dbo.TR_TestRejectReviewReceipt ON dbo.ReviewOperationReceipts
            AFTER INSERT
            AS
            BEGIN
                IF EXISTS (SELECT 1 FROM inserted AS receipt
                    INNER JOIN dbo.__TestRejectReviewReceipt AS rejected ON rejected.OperationId = receipt.OperationId)
                    THROW 51001, 'Synthetic receipt persistence failure.', 1;
            END
            """);
        try
        {
            using var failedUpdate = await Change(HttpMethod.Put, rejectedUpdate, initialVersion);
            Assert.Equal(HttpStatusCode.InternalServerError, failedUpdate.StatusCode);
            Assert.False(await db.ReviewOperationReceipts.AsNoTracking().AnyAsync(row => row.OperationId == rejectedUpdate));
            Assert.Equal(5, (await db.Reviews.AsNoTracking().SingleAsync(row => row.Id == receipt.ReviewId)).Rating);
            using var failedDelete = await Change(HttpMethod.Delete, rejectedDelete, initialVersion);
            Assert.Equal(HttpStatusCode.InternalServerError, failedDelete.StatusCode);
            Assert.False(await db.ReviewOperationReceipts.AsNoTracking().AnyAsync(row => row.OperationId == rejectedDelete));
            Assert.True(await db.Reviews.AsNoTracking().AnyAsync(row => row.Id == receipt.ReviewId));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER dbo.TR_TestRejectReviewReceipt");
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.__TestRejectReviewReceipt");
        }
        var updates = await Task.WhenAll(Change(HttpMethod.Put, updateId, initialVersion), Change(HttpMethod.Put, updateId, initialVersion));
        using var update1 = updates[0]; using var update2 = updates[1];
        Assert.Single(updates, response => response.StatusCode == HttpStatusCode.OK);
        await AssertConflictAsync(Assert.Single(updates, response => response.StatusCode == HttpStatusCode.Conflict), "ReviewOperationCommitted");
        using var changedPayload = await Change(HttpMethod.Put, updateId, initialVersion, 3);
        Assert.Equal(HttpStatusCode.Conflict, changedPayload.StatusCode);
        var updateReceipt = await db.ReviewOperationReceipts.AsNoTracking().SingleAsync(row => row.OperationId == updateId);
        Assert.Equal("update", updateReceipt.Action);
        var staleId = Guid.NewGuid();
        using var stale = await Change(HttpMethod.Put, staleId, initialVersion);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.False(await db.ReviewOperationReceipts.AnyAsync(row => row.OperationId == staleId));
        var deleteId = Guid.NewGuid();
        var deletes = await Task.WhenAll(Change(HttpMethod.Delete, deleteId, updateReceipt.VersionTicks!.Value), Change(HttpMethod.Delete, deleteId, updateReceipt.VersionTicks.Value));
        using var delete1 = deletes[0]; using var delete2 = deletes[1];
        Assert.Single(deletes, response => response.StatusCode == HttpStatusCode.NoContent);
        await AssertConflictAsync(Assert.Single(deletes, response => response.StatusCode == HttpStatusCode.Conflict), "ReviewOperationCommitted");
        Assert.False(await db.Reviews.AsNoTracking().AnyAsync(row => row.Id == receipt.ReviewId));
        Assert.True(await db.ReviewOperationReceipts.AsNoTracking().AnyAsync(row => row.OperationId == deleteId && row.Action == "delete"));
        using var conflictingDelete = await Change(HttpMethod.Delete, deleteId, initialVersion);
        Assert.Equal(HttpStatusCode.Conflict, conflictingDelete.StatusCode);
        using var deletedReceipt = await Lookup(deleteId.ToString("D"), buyer.Token);
        Assert.Equal(HttpStatusCode.OK, deletedReceipt.StatusCode);
    }

    [Fact]
    public async Task ConcurrentCreationPersistsOneReviewAndUpdatesPublicListing()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var before = DateTimeOffset.UtcNow;
        const string plainText = "<b>Plain text</b>";
        var payload = new { productId = product.Id, rating = 5, comment = $"  {plainText}  " };
        var responses = await Task.WhenAll(PostReviewAsync(order, buyer.Token, payload), PostReviewAsync(order, buyer.Token, payload));
        using var first = responses[0];
        using var second = responses[1];
        using var created = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        using var conflict = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertConflictAsync(conflict, "ReviewAlreadyExists");
        Assert.Null(created.Headers.Location);
        using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "comment", "createdAtUtc", "id", "rating", "reviewerDisplayName" },
            body.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

        var saved = await db.Reviews.AsNoTracking().SingleAsync(review => review.OrderId == order);
        Assert.Equal(product.Id, saved.ProductId);
        Assert.Equal(5, saved.Rating);
        Assert.Equal(plainText, saved.Comment);
        Assert.InRange(saved.CreatedAtUtc, before, DateTimeOffset.UtcNow);
        Assert.Null(saved.ModifiedAtUtc);
        Assert.Equal(saved.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), body.RootElement.GetProperty("id").GetString());
        Assert.Equal("Anonymous", body.RootElement.GetProperty("reviewerDisplayName").GetString());

        using var listing = await GetJsonAsync($"/api/products/{product.Id}/reviews?pageSize=1");
        Assert.Equal(saved.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), Assert.Single(listing.RootElement.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(1, listing.RootElement.GetProperty("totalReviewCount").GetInt32());
        Assert.Equal(5d, listing.RootElement.GetProperty("averageRating").GetDouble());
        using var again = await PostReviewAsync(order, buyer.Token, payload);
        await AssertConflictAsync(again, "ReviewAlreadyExists");
        Assert.Equal(PaymentStatus.Paid, (await db.Payments.AsNoTracking().SingleAsync(payment => payment.OrderId == order)).Status);
        Assert.NotNull((await db.Orders.AsNoTracking().SingleAsync(row => row.Id == order)).CollectedAtUtc);
    }

    [Fact]
    public async Task PurchaseMustBeOwnedAndPaidAndCollectedButProductCanBeHidden()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var other = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db, published: false);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var payload = new { productId = product.Id, rating = 4, comment = "  " };
        using var foreign = await PostReviewAsync(order, other.Token, payload);
        using var missing = await PostReviewAsync(Guid.NewGuid(), buyer.Token, payload);
        using var wrongProduct = await PostReviewAsync(order, buyer.Token, new { productId = int.MaxValue, rating = 4 });
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(missing.StatusCode, foreign.StatusCode);
        Assert.Equal(wrongProduct.StatusCode, foreign.StatusCode);

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.Orders SET PaymentState = {(int)OrderPaymentState.AwaitingPayment},
                PaymentMethod = {(int)PaymentMethod.OnlinePaymentAndCollect} WHERE Id = {order};
            UPDATE dbo.Payments SET Status = {(int)PaymentStatus.PendingSupplierVerification},
                Method = {(int)PaymentMethod.OnlinePaymentAndCollect}, TransactionReference = N'synthetic-unverified',
                ConfirmedAtUtc = NULL WHERE OrderId = {order};
            """);
        using var referenceOnly = await PostReviewAsync(order, buyer.Token, payload);
        await AssertConflictAsync(referenceOnly, "PurchaseNotEligible");

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.Orders SET PaymentState = {(int)OrderPaymentState.PaymentConfirmed},
                CollectedAtUtc = NULL WHERE Id = {order};
            UPDATE dbo.Payments SET Status = {(int)PaymentStatus.Paid}, ConfirmedAtUtc = SYSUTCDATETIME()
                WHERE OrderId = {order};
            """);
        using var incomplete = await PostReviewAsync(order, buyer.Token, payload);
        await AssertConflictAsync(incomplete, "PurchaseNotEligible");
        Assert.False(await db.Reviews.AnyAsync(review => review.OrderId == order));

        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Orders SET CollectedAtUtc = SYSUTCDATETIME() WHERE Id = {order}");
        using var created = await PostReviewAsync(order, buyer.Token, payload);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Null((await db.Reviews.SingleAsync(review => review.OrderId == order)).Comment);
        using var hidden = await fixture.Client.GetAsync($"/api/products/{product.Id}/reviews");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Fact]
    public async Task RejectsInvalidBodiesAndProtectsServerManagedFields()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var buyer = await CreateReviewBuyerAsync(services);
        var db = services.GetRequiredService<ApplicationDbContext>();
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);

        string[] invalidBodies =
        [
            "{", "null", "{}", """{"productId":1}""", """{"rating":5}""",
            """{"productId":0,"rating":5}""", """{"productId":1,"rating":0}""",
            """{"productId":1,"rating":6}""", """{"productId":1,"rating":4.5}""",
            """{"productId":"1","rating":5}""", """{"productId":1,"rating":"5"}""",
            """{"productId":1,"rating":5,"buyerId":"synthetic"}""",
            """{"productId":1,"rating":5,"createdAtUtc":"2026-12-01T00:00:00Z"}""",
            JsonSerializer.Serialize(new { productId = product.Id, rating = 5, comment = new string('a', 1001) })
        ];
        foreach (var json in invalidBodies)
        {
            using var invalid = await PostReviewJsonAsync(order.ToString(), buyer.Token, json);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        using var badOrder = await PostReviewAsync(Guid.Empty, buyer.Token, new { productId = product.Id, rating = 5 });
        Assert.Equal(HttpStatusCode.BadRequest, badOrder.StatusCode);
        using var badRoute = await PostReviewJsonAsync("bad-id", buyer.Token, """{"productId":1,"rating":5}""");
        Assert.Equal(HttpStatusCode.NotFound, badRoute.StatusCode);
        using var boundary = await PostReviewAsync(order, buyer.Token,
            new { productId = product.Id, rating = 1, comment = new string('a', 1000) });
        Assert.Equal(HttpStatusCode.Created, boundary.StatusCode);
        Assert.Equal(1000, (await db.Reviews.SingleAsync(row => row.OrderId == order)).Comment!.Length);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task ReviewWritesRejectInvalidExpiredRevokedInactiveAndRemovedRoleCredentials(string method)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var inactive = await CreateReviewBuyerAsync(services);
        var removed = await CreateReviewBuyerAsync(services);
        var revoked = await CreateReviewBuyerAsync(services);
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var supplierToken = await fixture.LoginAsync(supplier.Email, supplier.Password);
        await db.Users.Where(user => user.Id == inactive.UserId).ExecuteUpdateAsync(
            updates => updates.SetProperty(user => user.IsActive, false));
        await db.UserRoles.Where(role => role.UserId == removed.UserId).ExecuteDeleteAsync();
        Assert.True(await services.GetRequiredService<IAuthSessionService>().RevokeSessionAsync(revoked.Session.RefreshCredential));

        var config = services.GetRequiredService<IConfiguration>();
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(buyer.Token);
        parsed.Payload[JwtRegisteredClaimNames.Exp] = DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds();
        parsed.Payload[JwtRegisteredClaimNames.Iat] = DateTimeOffset.UtcNow.AddMinutes(-20).ToUnixTimeSeconds();
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Convert.FromBase64String(config["Jwt:SigningKey"]!)), JwtOptions.Algorithm);
        var expired = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(new JwtHeader(credentials), parsed.Payload));

        foreach (var token in new[] { null, "invalid", expired, inactive.Token, removed.Token, revoked.Token })
        {
            using var unauthorized = await SendReviewWriteAsync(token);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        }
        foreach (var token in new[] { fixture.AdminAccessToken, supplierToken })
        {
            using var forbidden = await SendReviewWriteAsync(token);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        Task<HttpResponseMessage> SendReviewWriteAsync(string? token) => method switch
        {
            "POST" => PostReviewAsync(Guid.NewGuid(), token, new { productId = 1, rating = 5 }),
            "PUT" => PutReviewAsync(1, token, new { rating = 5 }),
            "DELETE" => DeleteReviewAsync("1", token),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };
    }

    [Fact]
    public async Task UnrelatedSqlErrorRollsBackAndReturnsGenericFailure()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE dbo.Reviews WITH NOCHECK ADD CONSTRAINT CK_TestRejectRating CHECK (Rating <> 2)");
        try
        {
            using var failure = await PostReviewAsync(order, buyer.Token, new { productId = product.Id, rating = 2 });
            Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
            Assert.DoesNotContain("CK_TestRejectRating", await failure.Content.ReadAsStringAsync());
            Assert.False(await db.Reviews.AnyAsync(review => review.OrderId == order));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.Reviews DROP CONSTRAINT CK_TestRejectRating");
        }

        using var retry = await PostReviewAsync(order, buyer.Token, new { productId = product.Id, rating = 2 });
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
    }

    [Fact]
    public async Task CancellationWhileWaitingForPurchaseLockLeavesNoReview()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        await using var writer = fixture.Services.CreateAsyncScope();

        await using (var blocker = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT Id FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK) WHERE Id = {order}");
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                writer.ServiceProvider.GetRequiredService<IReviewCreationService>().CreateAsync(order,
                    new CreateReviewRequest { ProductId = product.Id, Rating = 4 },
                    new(buyer.UserId, buyer.Session.TokenVersion), buyer.Session.SessionId, cancellation.Token));
        }

        Assert.False(await db.Reviews.AnyAsync(review => review.OrderId == order));
        using var retry = await PostReviewAsync(order, buyer.Token, new { productId = product.Id, rating = 4 });
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
    }

    private async Task<(Guid UserId, AuthSessionCredentials Session, string Token)> CreateReviewBuyerAsync(IServiceProvider services)
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var db = services.GetRequiredService<ApplicationDbContext>();
        db.Buyers.Add(new Buyer { ApplicationUserId = buyer.UserId, FullName = "Private synthetic buyer" });
        await db.SaveChangesAsync();
        var stamp = await db.Users.Where(user => user.Id == buyer.UserId).Select(user => user.SecurityStamp).SingleAsync();
        var session = await services.GetRequiredService<IAuthSessionService>().CreateSessionAsync(buyer.UserId, UserRoles.Buyer, stamp!);
        Assert.NotNull(session);
        var token = services.GetRequiredService<IJwtTokenService>()
            .IssueAccessToken(buyer.UserId, UserRoles.Buyer, session.SessionId, session.TokenVersion);
        return (buyer.UserId, session, token.AccessToken);
    }

    private Task<HttpResponseMessage> PostReviewAsync(Guid order, string? token, object payload) =>
        PostReviewJsonAsync(order.ToString(), token, JsonSerializer.Serialize(payload));

    private async Task<HttpResponseMessage> PostReviewJsonAsync(string order, string? token, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/orders/{order}/review")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return await fixture.Client.SendAsync(request);
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, body.GetProperty("code").GetString());
    }
}
