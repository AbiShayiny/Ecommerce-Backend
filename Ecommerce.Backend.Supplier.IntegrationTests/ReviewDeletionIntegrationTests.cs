using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductReviewsIntegrationTests
{
    [Fact]
    public async Task CompleteReviewLifecyclePreservesPurchaseAndRequiresEligibilityForReplacement()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var other = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var path = $"/api/products/{product.Id}/reviews";
        using var initiallyEmpty = await GetJsonAsync(path);
        AssertEmptyListing(initiallyEmpty.RootElement);

        var initialPayment = await db.Payments.AsNoTracking().SingleAsync(payment => payment.OrderId == order);
        var initialOrder = await db.Orders.AsNoTracking().SingleAsync(row => row.Id == order);
        using var create = await PostReviewAsync(order, buyer.Token, new { productId = product.Id, rating = 2, comment = "First" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var id = long.Parse(created.RootElement.GetProperty("id").GetString()!);
        using (var ownLookupRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/orders/{order}/reviews/{product.Id}"))
        {
            ownLookupRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", buyer.Token);
            using var ownLookup = await fixture.Client.SendAsync(ownLookupRequest);
            Assert.Equal(HttpStatusCode.OK, ownLookup.StatusCode);
            using var ownedJson = JsonDocument.Parse(await ownLookup.Content.ReadAsStringAsync());
            Assert.Equal(id.ToString(System.Globalization.CultureInfo.InvariantCulture), ownedJson.RootElement.GetProperty("id").GetString());
        }
        using (var foreignLookupRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/orders/{order}/reviews/{product.Id}"))
        {
            foreignLookupRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", other.Token);
            using var foreignLookup = await fixture.Client.SendAsync(foreignLookupRequest);
            Assert.Equal(HttpStatusCode.NotFound, foreignLookup.StatusCode);
        }
        using var firstListing = await GetJsonAsync(path);
        Assert.Equal(id.ToString(System.Globalization.CultureInfo.InvariantCulture), Assert.Single(firstListing.RootElement.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());

        using var update = await PutReviewAsync(id, buyer.Token, new { rating = 4, comment = "Edited" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var updated = await GetJsonAsync(path);
        Assert.Equal("Edited", Assert.Single(updated.RootElement.GetProperty("items").EnumerateArray()).GetProperty("comment").GetString());
        Assert.Equal(4d, updated.RootElement.GetProperty("averageRating").GetDouble());
        using var foreignUpdate = await PutReviewAsync(id, other.Token, new { rating = 1 });
        using var foreignDelete = await DeleteReviewAsync(id.ToString(), other.Token);
        using var missing = await DeleteReviewAsync(long.MaxValue.ToString(), buyer.Token);
        Assert.Equal(HttpStatusCode.NotFound, foreignUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignDelete.StatusCode);
        Assert.Equal(missing.StatusCode, foreignDelete.StatusCode);
        var foreignResult = JsonSerializer.Deserialize<JsonElement>(await foreignDelete.Content.ReadAsStringAsync());
        var missingResult = JsonSerializer.Deserialize<JsonElement>(await missing.Content.ReadAsStringAsync());
        Assert.Equal(missingResult.GetProperty("title").GetString(), foreignResult.GetProperty("title").GetString());

        using var deleted = await DeleteReviewAsync(id.ToString(), buyer.Token, """{"reviewId":9223372036854775807,"buyerId":"ignored"}""");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(await deleted.Content.ReadAsByteArrayAsync());
        using var nowEmpty = await GetJsonAsync(path);
        AssertEmptyListing(nowEmpty.RootElement);
        using var deletedUpdate = await PutReviewAsync(id, buyer.Token, new { rating = 1 });
        using var repeated = await DeleteReviewAsync(id.ToString(), buyer.Token);
        Assert.Equal(HttpStatusCode.NotFound, deletedUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, repeated.StatusCode);

        var savedOrder = await db.Orders.AsNoTracking().SingleAsync(row => row.Id == order);
        var savedPayment = await db.Payments.AsNoTracking().SingleAsync(payment => payment.OrderId == order);
        Assert.Equal(initialOrder.BuyerUserId, savedOrder.BuyerUserId);
        Assert.Equal(initialOrder.CollectedAtUtc, savedOrder.CollectedAtUtc);
        Assert.Equal(initialOrder.PaymentState, savedOrder.PaymentState);
        Assert.Equal(initialPayment.Status, savedPayment.Status);
        Assert.Equal(initialPayment.AmountDue, savedPayment.AmountDue);
        Assert.Equal(initialPayment.ConfirmedAtUtc, savedPayment.ConfirmedAtUtc);
        Assert.True(await db.Set<OrderItem>().AnyAsync(item => item.OrderId == order && item.ProductId == product.Id));
        Assert.True(await db.Buyers.AnyAsync(row => row.ApplicationUserId == buyer.UserId));
        Assert.True(await db.Users.AnyAsync(row => row.Id == buyer.UserId));
        Assert.True(await db.Suppliers.AnyAsync(row => row.Id == product.SupplierId));
        Assert.True(await db.AuthSessions.AnyAsync(row => row.Id == buyer.Session.SessionId && row.RevokedAtUtc == null));
        Assert.Equal(product.Name, await db.Set<Ecommerce_Backend.Domain.Entities.Product.Product>()
            .Where(row => row.Id == product.Id).Select(row => row.Name).SingleAsync());

        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Orders SET CollectedAtUtc = NULL WHERE Id = {order}");
        var replacement = new { productId = product.Id, rating = 5, comment = "Replacement" };
        using var ineligible = await PostReviewAsync(order, buyer.Token, replacement);
        await AssertConflictAsync(ineligible, "PurchaseNotEligible");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.Orders SET CollectedAtUtc = {initialOrder.CollectedAtUtc} WHERE Id = {order}");

        var responses = await Task.WhenAll(PostReviewAsync(order, buyer.Token, replacement), PostReviewAsync(order, buyer.Token, replacement));
        using var first = responses[0];
        using var second = responses[1];
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        await AssertConflictAsync(Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict), "ReviewAlreadyExists");
        using var final = await GetJsonAsync(path);
        var item = Assert.Single(final.RootElement.GetProperty("items").EnumerateArray());
        Assert.NotEqual(id.ToString(System.Globalization.CultureInfo.InvariantCulture), item.GetProperty("id").GetString());
        Assert.Equal("Anonymous", item.GetProperty("reviewerDisplayName").GetString());
        Assert.Equal(1, final.RootElement.GetProperty("totalReviewCount").GetInt32());
        Assert.Equal(5d, final.RootElement.GetProperty("averageRating").GetDouble());
    }

    [Fact]
    public async Task DeleteRemovesOnlyTargetAndConcurrentUpdateCannotResurrectIt()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var other = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var otherOrder = await CreatePurchaseAsync(db, product, other.UserId);
        var remainingOrder = await CreatePurchaseAsync(db, product, buyer.UserId);
        var date = DateTimeOffset.UtcNow.AddDays(-1);
        await InsertReviewAsync(db, order, product.Id, 3, null, date);
        await InsertReviewAsync(db, otherOrder, product.Id, 4, "Other buyer", date.AddHours(1));
        await InsertReviewAsync(db, remainingOrder, product.Id, 1, "Unchanged", date.AddHours(2));
        var target = await db.Reviews.Where(row => row.OrderId == order).Select(row => row.Id).SingleAsync();
        var remaining = await db.Reviews.Where(row => row.OrderId == remainingOrder).Select(row => row.Id).SingleAsync();
        var path = $"/api/products/{product.Id}/reviews";
        using var before = await GetJsonAsync(path);
        Assert.Equal(3, before.RootElement.GetProperty("totalReviewCount").GetInt32());
        Assert.Equal(8d / 3, before.RootElement.GetProperty("averageRating").GetDouble(), 12);
        var responses = await Task.WhenAll(DeleteReviewAsync(target.ToString(), buyer.Token),
            DeleteReviewAsync(target.ToString(), buyer.Token), DeleteReviewAsync(target.ToString(), other.Token),
            PutReviewAsync(target, buyer.Token, new { rating = 5 }));
        try
        {
            Assert.Contains(responses[0].StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.NotFound });
            Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.NotFound });
            Assert.Single(responses.Take(2), response => response.StatusCode == HttpStatusCode.NoContent);
            Assert.Equal(HttpStatusCode.NotFound, responses[2].StatusCode);
            Assert.Contains(responses[3].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
        Assert.False(await db.Reviews.AnyAsync(row => row.Id == target));
        using var first = await GetJsonAsync($"{path}?pageSize=1");
        using var second = await GetJsonAsync($"{path}?pageSize=1&page=2");
        Assert.Equal(2, first.RootElement.GetProperty("totalReviewCount").GetInt32());
        Assert.Equal(2, first.RootElement.GetProperty("totalPages").GetInt32());
        Assert.Equal(2.5d, first.RootElement.GetProperty("averageRating").GetDouble());
        Assert.Equal(remaining.ToString(System.Globalization.CultureInfo.InvariantCulture), Assert.Single(first.RootElement.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal("Other buyer", Assert.Single(second.RootElement.GetProperty("items").EnumerateArray()).GetProperty("comment").GetString());
        Assert.Null(await db.Reviews.Where(row => row.OrderId == otherOrder).Select(row => row.ModifiedAtUtc).SingleAsync());
        using var stillEditable = await PutReviewAsync(remaining, buyer.Token, new { rating = 2 });
        Assert.Equal(HttpStatusCode.OK, stillEditable.StatusCode);
    }

    [Fact]
    public async Task DeletionHandlesInvalidIdsRollbackCancellationAndSessionRevocation()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db, published: false);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        await InsertReviewAsync(db, order, product.Id, 4, null, DateTimeOffset.UtcNow);
        var id = await db.Reviews.Where(row => row.OrderId == order).Select(row => row.Id).SingleAsync();
        foreach (var invalid in new[] { "0", "-1" })
        {
            using var response = await DeleteReviewAsync(invalid, buyer.Token);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        foreach (var unmatched in new[] { "", "invalid", "9223372036854775808" })
        {
            using var response = await DeleteReviewAsync(unmatched, buyer.Token);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        await using var writer = fixture.Services.CreateAsyncScope();
        var deletionService = writer.ServiceProvider.GetRequiredService<IReviewDeletionService>();
        var account = new AuthenticatedJwtAccount(buyer.UserId, buyer.Session.TokenVersion);
        await using (var blocker = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK) WHERE Id = {order}");
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => deletionService.DeleteAsync(
                id, account, buyer.Session.SessionId, cancellation.Token));
        }

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER dbo.TR_TestRejectReviewDelete ON dbo.Reviews AFTER DELETE AS
            BEGIN
                THROW 51001, 'Synthetic review failure.', 1;
            END
            """);
        try
        {
            using var failure = await DeleteReviewAsync(id.ToString(), buyer.Token);
            Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
            Assert.DoesNotContain("Synthetic review failure", await failure.Content.ReadAsStringAsync());
            Assert.True(await db.Reviews.AnyAsync(row => row.Id == id));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER dbo.TR_TestRejectReviewDelete");
        }

        Task<ReviewDeletionOutcome> waiting;
        await using (var blocker = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK) WHERE Id = {order}");
            waiting = deletionService.DeleteAsync(id, account, buyer.Session.SessionId, default);
            await using var revoker = fixture.Services.CreateAsyncScope();
            Assert.True(await revoker.ServiceProvider.GetRequiredService<IAuthSessionService>()
                .RevokeSessionAsync(buyer.Session.RefreshCredential));
            await blocker.CommitAsync();
        }
        Assert.Equal(ReviewDeletionOutcome.Unauthorized, await waiting);
        Assert.True(await db.Reviews.AnyAsync(row => row.Id == id));

        var newSession = await services.GetRequiredService<IAuthSessionService>().CreateSessionAsync(buyer.UserId,
            buyer.Session.Role, (await db.Users.Where(user => user.Id == buyer.UserId)
                .Select(user => user.SecurityStamp).SingleAsync())!);
        Assert.NotNull(newSession);
        var token = services.GetRequiredService<IJwtTokenService>()
            .IssueAccessToken(buyer.UserId, newSession.Role, newSession.SessionId, newSession.TokenVersion).AccessToken;
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Orders SET CollectedAtUtc = NULL WHERE Id = {order}");
        using var success = await DeleteReviewAsync(id.ToString(), token);
        Assert.Equal(HttpStatusCode.NoContent, success.StatusCode);
        using var hidden = await fixture.Client.GetAsync($"/api/products/{product.Id}/reviews");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    private async Task<HttpResponseMessage> DeleteReviewAsync(string reviewId, string? token, string? body = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/reviews/{reviewId}");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        request.Headers.TryAddWithoutValidation("If-Match", await GetReviewVersionTagAsync(reviewId));
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }
        return await fixture.Client.SendAsync(request);
    }

    private static void AssertEmptyListing(JsonElement listing)
    {
        Assert.Empty(listing.GetProperty("items").EnumerateArray());
        Assert.Equal(0, listing.GetProperty("totalReviewCount").GetInt32());
        Assert.Equal(0, listing.GetProperty("totalPages").GetInt32());
        Assert.Equal(JsonValueKind.Null, listing.GetProperty("averageRating").ValueKind);
    }
}
