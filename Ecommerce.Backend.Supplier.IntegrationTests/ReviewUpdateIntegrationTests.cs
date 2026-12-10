using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductReviewsIntegrationTests
{
    [Fact]
    public async Task OwnReviewUpdatePreservesIdentityAndOrderingAndRecalculatesAggregate()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var recentOrder = await CreatePurchaseAsync(db, product, buyer.UserId);
        var created = DateTimeOffset.UtcNow.AddDays(-2);
        await InsertReviewAsync(db, order, product.Id, 2, "original", created);
        await InsertReviewAsync(db, recentOrder, product.Id, 3, null, created.AddDays(1));
        var initial = await db.Reviews.AsNoTracking().SingleAsync(review => review.OrderId == order);
        var staleVersion = await GetReviewVersionTagAsync(initial.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var initialCollection = await db.Orders.Where(row => row.Id == order)
            .Select(row => row.CollectedAtUtc).SingleAsync();
        var before = DateTimeOffset.UtcNow;

        using var response = await PutReviewAsync(initial.Id, buyer.Token, new { rating = 5, comment = "  <b>literal</b>  " });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.NotEqual(staleVersion, response.Headers.ETag!.ToString());
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "comment", "createdAtUtc", "id", "rating", "reviewerDisplayName" },
            body.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(initial.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), body.RootElement.GetProperty("id").GetString());
        Assert.Equal("Anonymous", body.RootElement.GetProperty("reviewerDisplayName").GetString());

        using var stale = await PutReviewWithTagAsync(initial.Id, buyer.Token, new { rating = 1 }, staleVersion);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var missingVersion = await PutReviewWithTagAsync(initial.Id, buyer.Token, new { rating = 1 }, string.Empty);
        Assert.Equal((HttpStatusCode)428, missingVersion.StatusCode);

        var saved = await db.Reviews.AsNoTracking().SingleAsync(review => review.OrderId == order);
        Assert.Equal(initial.Id, saved.Id);
        Assert.Equal(product.Id, saved.ProductId);
        Assert.Equal(created, saved.CreatedAtUtc);
        Assert.Equal(5, saved.Rating);
        Assert.Equal("<b>literal</b>", saved.Comment);
        Assert.InRange(saved.ModifiedAtUtc!.Value, before, DateTimeOffset.UtcNow);
        Assert.Equal((buyer.UserId, initialCollection), await db.Orders.Where(row => row.Id == order)
            .Select(row => new ValueTuple<Guid, DateTimeOffset?>(row.BuyerUserId, row.CollectedAtUtc)).SingleAsync());
        Assert.Equal(product.Name, await db.Set<Ecommerce_Backend.Domain.Entities.Product.Product>()
            .Where(row => row.Id == product.Id).Select(row => row.Name).SingleAsync());

        using var firstPage = await GetJsonAsync($"/api/products/{product.Id}/reviews?pageSize=1");
        using var editedPage = await GetJsonAsync($"/api/products/{product.Id}/reviews?pageSize=1&page=2");
        Assert.Equal(3, Assert.Single(firstPage.RootElement.GetProperty("items").EnumerateArray()).GetProperty("rating").GetInt32());
        var edited = Assert.Single(editedPage.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(saved.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), edited.GetProperty("id").GetString());
        Assert.Equal("<b>literal</b>", edited.GetProperty("comment").GetString());
        Assert.Equal(2, editedPage.RootElement.GetProperty("totalReviewCount").GetInt32());
        Assert.Equal(4d, editedPage.RootElement.GetProperty("averageRating").GetDouble());
        using var duplicate = await PostReviewAsync(order, buyer.Token, new { productId = product.Id, rating = 4 });
        await AssertConflictAsync(duplicate, "ReviewAlreadyExists");
    }

    [Fact]
    public async Task NormalizedNoOpIssuesNoUpdateAndHiddenProductRemainsPrivate()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db, published: false);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        await InsertReviewAsync(db, order, product.Id, 4, "original", DateTimeOffset.UtcNow.AddDays(-1));
        var reviewId = await db.Reviews.Where(review => review.OrderId == order).Select(review => review.Id).SingleAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Orders SET CollectedAtUtc = NULL WHERE Id = {order}");
        using var edit = await PutReviewAsync(reviewId, buyer.Token, new { rating = 4, comment = " " });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        var previous = await db.Reviews.AsNoTracking().SingleAsync(review => review.Id == reviewId);
        Assert.Null(previous.Comment);
        Assert.NotNull(previous.ModifiedAtUtc);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER dbo.TR_TestRejectReviewUpdate ON dbo.Reviews AFTER UPDATE AS
            BEGIN
                THROW 51001, 'The no-change request attempted a review update.', 1;
            END
            """);
        try
        {
            using var noChange = await PutReviewAsync(reviewId, buyer.Token, new { rating = 4, comment = "" });
            Assert.Equal(HttpStatusCode.OK, noChange.StatusCode);
            using var omitted = await PutReviewAsync(reviewId, buyer.Token, new { rating = 4 });
            Assert.Equal(HttpStatusCode.OK, omitted.StatusCode);
            var saved = await db.Reviews.AsNoTracking().SingleAsync(review => review.Id == reviewId);
            Assert.Equal(previous.ModifiedAtUtc, saved.ModifiedAtUtc);
            Assert.Equal(previous.CreatedAtUtc, saved.CreatedAtUtc);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER dbo.TR_TestRejectReviewUpdate");
        }

        using var hidden = await fixture.Client.GetAsync($"/api/products/{product.Id}/reviews");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Fact]
    public async Task RejectsForeignAndInvalidReviewUpdates()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var other = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        await InsertReviewAsync(db, order, product.Id, 5, null, DateTimeOffset.UtcNow);
        var id = await db.Reviews.Where(review => review.OrderId == order).Select(review => review.Id).SingleAsync();
        using var foreign = await PutReviewAsync(id, other.Token, new { rating = 1 });
        using var missing = await PutReviewAsync(long.MaxValue, buyer.Token, new { rating = 1 });
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(foreign.StatusCode, missing.StatusCode);
        using var badId = await PutReviewAsync(0, buyer.Token, new { rating = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, badId.StatusCode);
        using var malformedId = await PutReviewJsonAsync("bad", buyer.Token, """{"rating":4}""");
        Assert.Equal(HttpStatusCode.NotFound, malformedId.StatusCode);

        string[] invalid =
        [
            "{", "null", "{}", """{"rating":0}""", """{"rating":6}""", """{"rating":2.5}""", """{"rating":"4"}""",
            """{"rating":4,"comment":12}""", """{"rating":4,"productId":1}""", """{"rating":4,"buyerId":1}""",
            """{"rating":4,"orderId":"synthetic"}""", """{"rating":4,"modifiedAtUtc":"synthetic"}""",
            """{"rating":4,"unexpected":true}""",
            JsonSerializer.Serialize(new { rating = 4, comment = " " + new string('x', 1000) })
        ];
        foreach (var json in invalid)
        {
            using var response = await PutReviewJsonAsync(id.ToString(), buyer.Token, json);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(5, await db.Reviews.Where(review => review.Id == id).Select(review => review.Rating).SingleAsync());
        using var boundary = await PutReviewAsync(id, buyer.Token, new { rating = 1, comment = new string('x', 1000) });
        Assert.Equal(HttpStatusCode.OK, boundary.StatusCode);
    }

    [Fact]
    public async Task ConcurrentUpdatesSerializeAndRemovalReturnsNotFound()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var created = DateTimeOffset.UtcNow;
        await InsertReviewAsync(db, order, product.Id, 5, null, created);
        var id = await db.Reviews.Where(review => review.OrderId == order).Select(review => review.Id).SingleAsync();

        var responses = await Task.WhenAll(PutReviewAsync(id, buyer.Token, new { rating = 1, comment = "one" }),
            PutReviewAsync(id, buyer.Token, new { rating = 2, comment = "two" }));
        using var first = responses[0];
        using var second = responses[1];
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.PreconditionFailed);
        var saved = await db.Reviews.AsNoTracking().SingleAsync(review => review.OrderId == order);
        Assert.Contains((saved.Rating, saved.Comment), new (int, string?)[] { (1, "one"), (2, "two") });
        Assert.Equal(created, saved.CreatedAtUtc);

        Task<HttpResponseMessage> update;
        await using (var removal = await db.Database.BeginTransactionAsync())
        {
            await db.Reviews.Where(review => review.Id == id).ExecuteDeleteAsync();
            update = PutReviewAsync(id, buyer.Token, new { rating = 3 });
            await removal.CommitAsync();
        }
        using var disappeared = await update;
        Assert.Equal(HttpStatusCode.NotFound, disappeared.StatusCode);
        Assert.False(await db.Reviews.AnyAsync(review => review.OrderId == order));
    }

    [Fact]
    public async Task CancellationAndUnrelatedSqlFailureLeaveReviewUnchanged()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyer = await CreateReviewBuyerAsync(services);
        var product = await CreateProductAsync(db);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        await InsertReviewAsync(db, order, product.Id, 5, null, DateTimeOffset.UtcNow);
        var id = await db.Reviews.Where(review => review.OrderId == order).Select(review => review.Id).SingleAsync();
        await using var writer = fixture.Services.CreateAsyncScope();
        var updateService = writer.ServiceProvider.GetRequiredService<IReviewUpdateService>();
        var account = new AuthenticatedJwtAccount(buyer.UserId, buyer.Session.TokenVersion);
        await using (var blocker = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK) WHERE Id = {order}");
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => updateService.UpdateAsync(id,
                new UpdateReviewRequest { Rating = 2 }, account, buyer.Session.SessionId, cancellation.Token));
        }

        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE dbo.Reviews WITH NOCHECK ADD CONSTRAINT CK_TestRejectReviewUpdate CHECK (Rating <> 2)");
        try
        {
            using var failed = await PutReviewAsync(id, buyer.Token, new { rating = 2 });
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.DoesNotContain("CK_TestRejectReviewUpdate", await failed.Content.ReadAsStringAsync());
            Assert.Equal(5, await db.Reviews.Where(review => review.Id == id).Select(review => review.Rating).SingleAsync());
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.Reviews DROP CONSTRAINT CK_TestRejectReviewUpdate");
        }

        Task<ReviewUpdateResult> pendingUpdate;
        await using (var blocker = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.Orders WITH (UPDLOCK, HOLDLOCK) WHERE Id = {order}");
            pendingUpdate = updateService.UpdateAsync(id, new UpdateReviewRequest { Rating = 2 },
                account, buyer.Session.SessionId, default);
            await using var revoker = fixture.Services.CreateAsyncScope();
            Assert.True(await revoker.ServiceProvider.GetRequiredService<IAuthSessionService>()
                .RevokeSessionAsync(buyer.Session.RefreshCredential));
            await blocker.CommitAsync();
        }

        var revoked = await pendingUpdate;
        Assert.Equal(ReviewUpdateOutcome.Unauthorized, revoked.Outcome);
        Assert.Equal(5, await db.Reviews.Where(review => review.Id == id).Select(review => review.Rating).SingleAsync());
    }

    private Task<HttpResponseMessage> PutReviewAsync(long id, string? token, object payload) =>
        PutReviewJsonAsync(id.ToString(), token, JsonSerializer.Serialize(payload));

    private Task<HttpResponseMessage> PutReviewWithTagAsync(long id, string? token, object payload, string? etag) =>
        SendReviewPutAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture), token,
            JsonSerializer.Serialize(payload), etag);

    private Task<HttpResponseMessage> PutReviewJsonAsync(string id, string? token, string json) =>
        SendReviewPutAsync(id, token, json, null);

    private async Task<HttpResponseMessage> SendReviewPutAsync(string id, string? token, string json, string? suppliedTag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/reviews/{id}")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        var tag = suppliedTag ?? await GetReviewVersionTagAsync(id);
        if (!string.IsNullOrEmpty(tag)) request.Headers.TryAddWithoutValidation("If-Match", tag);

        return await fixture.Client.SendAsync(request);
    }

    private async Task<string> GetReviewVersionTagAsync(string id)
    {
        if (!long.TryParse(id, out var reviewId)) return "\"review-639029376000000000\"";
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var timestamp = await db.Reviews.AsNoTracking().Where(row => row.Id == reviewId)
            .Select(row => row.ModifiedAtUtc ?? row.CreatedAtUtc).SingleOrDefaultAsync();
        return $"\"review-{(timestamp == default ? 639029376000000000L : timestamp.UtcTicks).ToString(System.Globalization.CultureInfo.InvariantCulture)}\"";
    }
}
