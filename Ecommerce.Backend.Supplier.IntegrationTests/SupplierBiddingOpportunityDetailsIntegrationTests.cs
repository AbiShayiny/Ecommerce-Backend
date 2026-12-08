using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierBiddingOpportunityDetailsIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string Route = "/api/supplier/bidding/opportunities/";

    [Fact]
    public async Task ReturnsOnlyMatchingItemsAndApprovedFieldsWithoutWritingBiddingData()
    {
        var eligibleCategoryId = await CreateSiblingCategoryAsync("DetailEligible");
        var otherCategoryId = await CreateSiblingCategoryAsync("DetailOther");
        var eligibleCategoryName = await ReadCategoryNameAsync(eligibleCategoryId);
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [eligibleCategoryId]);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();
        var published = await PublishAsync(buyerToken, Draft(
            [Item(eligibleCategoryId, 2), Item(otherCategoryId, 7), Item(eligibleCategoryId, 4)],
            DateTimeOffset.UtcNow.AddHours(1)));
        var now = DateTimeOffset.UtcNow;
        await SetWindowAsync(published.Id, now.AddMinutes(-1), now.AddHours(1));
        var (requestsBefore, itemsBefore) = await ReadBiddingCountsAsync();

        using var response = await SendAsync(published.Id, supplierToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = Assert.IsType<SupplierBiddingOpportunityDetailResponse>(
            await response.Content.ReadFromJsonAsync<SupplierBiddingOpportunityDetailResponse>());
        Assert.Equal(published.Id, detail.Id);
        Assert.Equal(BiddingRequestStatus.Open, detail.Status);
        Assert.True(detail.StartAtUtc <= DateTimeOffset.UtcNow);
        Assert.True(detail.EndAtUtc > DateTimeOffset.UtcNow);
        Assert.Equal(new[] { 2, 4 }, detail.Items.Select(item => item.Quantity).ToArray());
        Assert.Equal(new[] { eligibleCategoryId, eligibleCategoryId }, detail.Items.Select(item => item.CategoryId).ToArray());
        Assert.Equal(new[] { eligibleCategoryName, eligibleCategoryName }, detail.Items.Select(item => item.CategoryName).ToArray());
        Assert.Equal(new[] { published.Items[0].Id, published.Items[2].Id }, detail.Items.Select(item => item.Id).ToArray());

        var json = await response.Content.ReadAsStringAsync();
        foreach (var field in new[]
        {
            "buyerId", "buyerUserId", "email", "phone", "targetBudget", "deliveryLocation",
            "title", "productName", "specifications", "referenceProductId", "supplierId", "rowVersion"
        })
            Assert.DoesNotContain($"\"{field}\"", json, StringComparison.OrdinalIgnoreCase);

        Assert.Equal((requestsBefore, itemsBefore), await ReadBiddingCountsAsync());
    }

    [Fact]
    public async Task ReturnsNotFoundForMissingNonmatchingAndNonOpenOpportunities()
    {
        var eligibleCategoryId = await CreateSiblingCategoryAsync("DetailVisibility");
        var otherCategoryId = await CreateSiblingCategoryAsync("DetailHidden");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [eligibleCategoryId]);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();

        var draft = await CreateDraftAsync(buyerToken, Draft(Item(eligibleCategoryId, 1)));
        var future = await PublishAsync(buyerToken,
            Draft(Item(eligibleCategoryId, 2), DateTimeOffset.UtcNow.AddHours(1)));
        var closed = await PublishAsync(buyerToken, Draft(Item(eligibleCategoryId, 3)));
        var cancelled = await PublishAsync(buyerToken, Draft(Item(eligibleCategoryId, 4)));
        var awarded = await PublishAsync(buyerToken, Draft(Item(eligibleCategoryId, 5)));
        var expired = await PublishAsync(buyerToken, Draft(Item(eligibleCategoryId, 6)));
        var nonmatching = await PublishAsync(buyerToken, Draft(Item(otherCategoryId, 7)));

        var now = DateTimeOffset.UtcNow;
        await SetWindowAsync(future.Id, now.AddHours(1), now.AddHours(2));
        await SetWindowAsync(closed.Id, now.AddHours(-2), now.AddMinutes(-1));
        await SetWindowAsync(cancelled.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(awarded.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(expired.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(nonmatching.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetStatusAsync(cancelled.Id, BiddingRequestStatus.Cancelled, "Synthetic cancellation");
        await SetStatusAsync(awarded.Id, BiddingRequestStatus.Awarded);
        await SetStatusAsync(expired.Id, BiddingRequestStatus.Expired);

        var inaccessibleIds = new[]
        {
            long.MaxValue, draft.Id, future.Id, closed.Id, cancelled.Id, awarded.Id, expired.Id, nonmatching.Id
        };
        foreach (var id in inaccessibleIds)
        {
            using var response = await SendAsync(id, supplierToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task EnforcesSupplierAuthenticationApprovalAndSessionForDirectIdAccess()
    {
        var categoryId = await CreateSiblingCategoryAsync("DetailAuth");
        var approved = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var buyerToken = await NewBuyerTokenAsync();
        var request = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        var now = DateTimeOffset.UtcNow;
        await SetWindowAsync(request.Id, now.AddMinutes(-1), now.AddHours(1));

        var approvedToken = fixture.IssueToken(approved.UserId, UserRoles.Supplier);
        var pending = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var pendingToken = fixture.IssueToken(pending.UserId, UserRoles.Supplier);
        var rejected = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Rejected,
            rejectionReason: "Synthetic rejection");
        var rejectedToken = fixture.IssueToken(rejected.UserId, UserRoles.Supplier);
        var inactive = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, isActive: false);
        var inactiveToken = fixture.IssueToken(inactive.UserId, UserRoles.Supplier);
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var buyerRoleToken = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
        var adminToken = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);

        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, null);
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, "malformed-token");
        await ExpectAsync(HttpStatusCode.Forbidden, request.Id, buyerRoleToken);
        await ExpectAsync(HttpStatusCode.Forbidden, request.Id, adminToken);
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, pendingToken);
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, rejectedToken);
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, inactiveToken);
        await ExpectAsync(HttpStatusCode.OK, request.Id, approvedToken);

        var revoked = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var revokedToken = fixture.IssueToken(revoked.UserId, UserRoles.Supplier);
        await UpdateSessionAsync(ReadSessionId(revokedToken), session => session.RevokedAtUtc = DateTime.UtcNow);
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, revokedToken);

        var noCategories = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var noCategoriesToken = fixture.IssueToken(noCategories.UserId, UserRoles.Supplier);
        await ExpectAsync(HttpStatusCode.NotFound, request.Id, noCategoriesToken);
    }

    private async Task<int> CreateSiblingCategoryAsync(string label)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var baseCategory = await db.Set<CategoryEntity>()
            .SingleAsync(category => category.Id == fixture.RegistrationCategoryId);
        var category = new CategoryEntity
        {
            Name = $"{label} {Guid.NewGuid():N}",
            Code = $"{label.ToLowerInvariant()}-{Guid.NewGuid():N}",
            ParentId = baseCategory.ParentId,
            IsActive = true
        };
        db.Set<CategoryEntity>().Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private async Task<string> ReadCategoryNameAsync(int categoryId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<CategoryEntity>().Where(category => category.Id == categoryId)
            .Select(category => category.Name).SingleAsync();
    }

    private async Task SetWindowAsync(long requestId, DateTimeOffset startAtUtc, DateTimeOffset endAtUtc)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests
            SET PublishedAtUtc = CASE WHEN PublishedAtUtc > {startAtUtc.ToUniversalTime()} THEN {startAtUtc.ToUniversalTime()} ELSE PublishedAtUtc END,
                StartAtUtc = {startAtUtc.ToUniversalTime()}, EndAtUtc = {endAtUtc.ToUniversalTime()}
            WHERE Id = {requestId}
            """);
    }

    private async Task SetStatusAsync(long requestId, BiddingRequestStatus status, string? reason = null)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (status == BiddingRequestStatus.Cancelled)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.BiddingRequests
                SET Status = {(int)status}, CancelledAtUtc = {DateTimeOffset.UtcNow}, CancellationReason = {reason}
                WHERE Id = {requestId}
                """);
        }
        else
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.BiddingRequests SET Status = {(int)status} WHERE Id = {requestId}
                """);
        }
    }

    private async Task<(int Requests, int Items)> ReadBiddingCountsAsync()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await db.BiddingRequests.CountAsync(), await db.BiddingRequestItems.CountAsync());
    }

    private async Task UpdateSessionAsync(Guid sessionId, Action<AuthSession> update)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var session = await db.AuthSessions.SingleAsync(value => value.Id == sessionId);
        update(session);
        await db.SaveChangesAsync();
    }

    private async Task<BiddingRequestResponse> CreateDraftAsync(string buyerToken, SaveBiddingDraft draft) =>
        await ReadAsync<BiddingRequestResponse>(HttpStatusCode.Created, HttpMethod.Post,
            "/api/buyer/bidding/requests", buyerToken, draft);

    private async Task<BiddingRequestResponse> PublishAsync(
        string buyerToken, SaveBiddingDraft draft, BiddingRequestResponse? created = null)
    {
        var request = created ?? await CreateDraftAsync(buyerToken, draft);
        return await ReadAsync<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post,
            $"/api/buyer/bidding/requests/{request.Id}/publish", buyerToken, new { request.RowVersion });
    }

    private SaveBiddingDraft Draft(params BiddingRequestItemInput[] items) => Draft(items, null);

    private SaveBiddingDraft Draft(BiddingRequestItemInput item, DateTimeOffset? requestedStart = null) =>
        Draft([item], requestedStart);

    private SaveBiddingDraft Draft(BiddingRequestItemInput[] items, DateTimeOffset? requestedStart) => new()
    {
        Title = "Private API 12 test title",
        DeliveryLocation = "Private test address",
        TargetBudget = 12345,
        RequestedStartAtUtc = requestedStart,
        Items = items
    };

    private static BiddingRequestItemInput Item(int categoryId, int quantity) => new()
    {
        CategoryId = categoryId,
        ProductName = "Private test item description",
        Quantity = quantity,
        Specifications = "Private test specifications",
        TargetBudget = 500
    };

    private async Task<string> NewBuyerTokenAsync()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        return fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
    }

    private async Task<T> ReadAsync<T>(HttpStatusCode expected, HttpMethod method,
        string path, string token, object? body = null)
    {
        using var response = await SendRawAsync(method, path, token, body);
        Assert.Equal(expected, response.StatusCode);
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }

    private async Task ExpectAsync(HttpStatusCode expected, long id, string? token)
    {
        using var response = await SendAsync(id, token);
        Assert.Equal(expected, response.StatusCode);
    }

    private Task<HttpResponseMessage> SendAsync(long id, string? token) =>
        SendRawAsync(HttpMethod.Get, Route + id, token);

    private async Task<HttpResponseMessage> SendRawAsync(
        HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }

    private static Guid ReadSessionId(string token) => Guid.Parse(
        new JwtSecurityTokenHandler().ReadJwtToken(token).Claims
            .Single(claim => claim.Type == JwtOptions.SessionClaimType).Value);
}
