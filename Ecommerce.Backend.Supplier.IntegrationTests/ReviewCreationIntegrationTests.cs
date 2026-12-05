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
        Assert.Equal(saved.Id, body.RootElement.GetProperty("id").GetInt64());
        Assert.Equal("Anonymous", body.RootElement.GetProperty("reviewerDisplayName").GetString());

        using var listing = await GetJsonAsync($"/api/products/{product.Id}/reviews?pageSize=1");
        Assert.Equal(saved.Id, Assert.Single(listing.RootElement.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt64());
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
