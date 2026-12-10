using System.Net;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Order;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed partial class ProductReviewsIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task AnonymousListingReturnsStablePagesWithProductWideStatisticsAndSafeFields()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateProductAsync(db);
        var unrelated = await CreateProductAsync(db);
        var hidden = await CreateProductAsync(db, published: false);
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var date = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        const string comment = "<script>alert('review text')</script>";
        await InsertReviewAsync(db, await CreatePurchaseAsync(db, product, buyer.UserId), product.Id, 1, null, date.AddDays(-1));
        await InsertReviewAsync(db, await CreatePurchaseAsync(db, product, buyer.UserId), product.Id, 4, null, date);
        await InsertReviewAsync(db, await CreatePurchaseAsync(db, product, buyer.UserId), product.Id, 5, comment, date);
        await InsertReviewAsync(db, await CreatePurchaseAsync(db, unrelated, buyer.UserId), unrelated.Id, 1, null, date);
        await InsertReviewAsync(db, await CreatePurchaseAsync(db, hidden, buyer.UserId), hidden.Id, 2, null, date);

        var path = $"/api/products/{product.Id}/reviews";
        using var first = await GetJsonAsync($"{path}?pageSize=1");
        using var second = await GetJsonAsync($"{path}?page=2&pageSize=1");
        using var third = await GetJsonAsync($"{path}?page=3&pageSize=1");
        using var far = await GetJsonAsync($"{path}?page={int.MaxValue}&pageSize=100");
        using var defaults = await GetJsonAsync(path);
        var firstItem = Assert.Single(first.RootElement.GetProperty("items").EnumerateArray());
        var secondItem = Assert.Single(second.RootElement.GetProperty("items").EnumerateArray());
        var thirdItem = Assert.Single(third.RootElement.GetProperty("items").EnumerateArray());

        Assert.Equal(5, firstItem.GetProperty("rating").GetInt32());
        Assert.Equal(4, secondItem.GetProperty("rating").GetInt32());
        Assert.Equal(1, thirdItem.GetProperty("rating").GetInt32());
        Assert.True(long.Parse(firstItem.GetProperty("id").GetString()!) > long.Parse(secondItem.GetProperty("id").GetString()!));
        Assert.Equal(comment, firstItem.GetProperty("comment").GetString());
        Assert.Equal(JsonValueKind.Null, secondItem.GetProperty("comment").ValueKind);
        Assert.Equal(date, firstItem.GetProperty("createdAtUtc").GetDateTimeOffset());
        Assert.Equal("Anonymous", firstItem.GetProperty("reviewerDisplayName").GetString());
        Assert.Equal(new[] { "comment", "createdAtUtc", "id", "rating", "reviewerDisplayName" },
            firstItem.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(buyer.Email, defaults.RootElement.GetRawText());
        Assert.Equal(1, defaults.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(20, defaults.RootElement.GetProperty("pageSize").GetInt32());
        Assert.Equal(3, first.RootElement.GetProperty("totalPages").GetInt32());
        Assert.Equal(2, second.RootElement.GetProperty("page").GetInt32());
        Assert.Empty(far.RootElement.GetProperty("items").EnumerateArray());
        foreach (var page in new[] { first, second, third, far, defaults })
        {
            Assert.Equal(3, page.RootElement.GetProperty("totalReviewCount").GetInt32());
            Assert.Equal(10d / 3, page.RootElement.GetProperty("averageRating").GetDouble(), 12);
        }

        using var hiddenResponse = await fixture.Client.GetAsync($"/api/products/{hidden.Id}/reviews");
        Assert.Equal(HttpStatusCode.NotFound, hiddenResponse.StatusCode);
        using var privateResponse = await fixture.Client.GetAsync("/api/admin/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, privateResponse.StatusCode);
    }

    [Fact]
    public async Task MissingAndHiddenProductsReturnNotFoundAndVisibleProductCanHaveNoReviews()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var visible = await CreateProductAsync(db);
        var hidden = await CreateProductAsync(db, published: false);

        using var empty = await GetJsonAsync($"/api/products/{visible.Id}/reviews");
        Assert.Empty(empty.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(0, empty.RootElement.GetProperty("totalReviewCount").GetInt32());
        Assert.Equal(0, empty.RootElement.GetProperty("totalPages").GetInt32());
        Assert.Equal(JsonValueKind.Null, empty.RootElement.GetProperty("averageRating").ValueKind);

        foreach (var productId in new[] { hidden.Id, int.MaxValue })
        {
            using var response = await fixture.Client.GetAsync($"/api/products/{productId}/reviews");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("0/reviews")]
    [InlineData("1/reviews?page=0")]
    [InlineData("1/reviews?pageSize=0")]
    [InlineData("1/reviews?pageSize=101")]
    [InlineData("1/reviews?pageSize=abc")]
    [InlineData("1/reviews?pageSize=")]
    [InlineData("1/reviews?page=1&page=2")]
    [InlineData("1/reviews?page=2147483648")]
    public async Task InvalidPaginationOrProductIdReturnsBadRequest(string path)
    {
        using var response = await fixture.Client.GetAsync($"/api/products/{path}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AppliedMigrationEnforcesPurchaseRatingCommentAndUniqueness()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(db.Database.GetMigrations().ToArray(), (await db.Database.GetAppliedMigrationsAsync()).ToArray());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());

        var product = await CreateProductAsync(db);
        var unrelated = await CreateProductAsync(db);
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var order = await CreatePurchaseAsync(db, product, buyer.UserId);
        var date = DateTimeOffset.UtcNow;
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() =>
            InsertReviewAsync(db, order, unrelated.Id, 5, null, date))).Number);
        foreach (var rating in new[] { 0, 6 })
        {
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() =>
                InsertReviewAsync(db, order, product.Id, rating, null, date))).Number);
        }

        var oversized = await Assert.ThrowsAsync<SqlException>(() =>
            InsertReviewAsync(db, order, product.Id, 5, new string('x', 1001), date));
        Assert.Contains(oversized.Number, new[] { 2628, 8152 });
        await InsertReviewAsync(db, order, product.Id, 5, new string('x', 1000), date);
        var duplicate = await Assert.ThrowsAsync<SqlException>(() =>
            InsertReviewAsync(db, order, product.Id, 5, null, date));
        Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM dbo.OrderItems WHERE OrderId = {order} AND ProductId = {product.Id}"))).Number);
    }

    private async Task<JsonDocument> GetJsonAsync(string path)
    {
        using var response = await fixture.Client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {body}");
        Assert.True(response.Headers.CacheControl?.NoStore);
        return JsonDocument.Parse(body);
    }

    private async Task<ProductEntity> CreateProductAsync(ApplicationDbContext db, bool published = true)
    {
        var supplier = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Approved, categoryIds: [fixture.RegistrationCategoryId]);
        var product = new ProductEntity
        {
            SupplierId = supplier.SupplierId,
            CategoryId = fixture.RegistrationCategoryId,
            Name = $"Synthetic review product {Guid.NewGuid():N}",
            Description = "Synthetic review integration fixture.",
            Price = 10m,
            StockQuantity = 10,
            WarrantyDurationMonths = 12,
            CreatedAt = DateTime.UtcNow
        };
        Assert.True(product.TryAddImage(new ProductImage($"synthetic-{Guid.NewGuid():N}")));
        db.Set<ProductEntity>().Add(product);
        await db.SaveChangesAsync();
        if (published)
        {
            Assert.True(product.TryApproveImage(Assert.Single(product.Images).Id));
            Assert.True(product.TryPublish());
            await db.SaveChangesAsync();
        }
        return product;
    }

    private static async Task<Guid> CreatePurchaseAsync(ApplicationDbContext db, ProductEntity product, Guid buyerId)
    {
        var order = Guid.NewGuid();
        var date = DateTimeOffset.UtcNow.AddDays(-30);
        var method = (int)PaymentMethod.PayOnCollection;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO dbo.Orders (Id, BuyerUserId, SupplierId, Total, Currency, PaymentMethod, PaymentState,
                IsPickupEnrolled, PickupCollectionAddress, PickupCollectionDistrict, CreatedAtUtc, ReadyAtUtc, CollectedAtUtc)
            VALUES ({order}, {buyerId}, {product.SupplierId}, {product.Price}, 'LKR', {method},
                {(int)OrderPaymentState.PaymentConfirmed}, 1, 'Synthetic address', 'Synthetic district', {date}, {date}, {date});
            INSERT INTO dbo.Payments (OrderId, Method, AmountDue, Status, ConfirmedAtUtc)
            VALUES ({order}, {method}, {product.Price}, {(int)PaymentStatus.Paid}, {date});
            INSERT INTO dbo.OrderItems (OrderId, ProductId, ProductName, Quantity, UnitPrice, LineTotal)
            VALUES ({order}, {product.Id}, {product.Name}, 1, {product.Price}, {product.Price});
            """);
        return order;
    }

    private static Task<int> InsertReviewAsync(
        ApplicationDbContext db, Guid order, int product, int rating, string? comment, DateTimeOffset created) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO dbo.Reviews (OrderId, ProductId, Rating, Comment, CreatedAtUtc)
            VALUES ({order}, {product}, {rating}, {comment}, {created})
            """);
}
