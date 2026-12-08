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

public sealed class SupplierBiddingOpportunitiesIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string Route = "/api/supplier/bidding/opportunities";

    [Fact]
    public async Task ReturnsDistinctOpenOpportunitiesWithOnlyEligibleItemsAndApprovedFields()
    {
        var selectedCategory = await CreateSiblingCategoryAsync("OpportunitySelected");
        var expectedCategoryName = await ReadCategoryNameAsync(selectedCategory);
        var otherCategory = await CreateSiblingCategoryAsync("Unselected");
        var inactiveCategory = await CreateSiblingCategoryAsync("Inactive");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [selectedCategory, inactiveCategory]);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();

        var mixed = await PublishAsync(buyerToken, Draft(
            Item(selectedCategory, 2), Item(otherCategory, 3), Item(selectedCategory, 4)));
        var second = await PublishAsync(buyerToken, Draft(Item(selectedCategory, 1)));
        var unselected = await PublishAsync(buyerToken, Draft(Item(otherCategory, 7)));
        var inactive = await PublishAsync(buyerToken, Draft(Item(inactiveCategory, 5)));
        var now = DateTimeOffset.UtcNow;
        var sharedDeadline = now.AddHours(2);
        await SetWindowAsync(mixed.Id, now.AddMinutes(-1), sharedDeadline);
        await SetWindowAsync(second.Id, now.AddMinutes(-1), sharedDeadline);
        await SetWindowAsync(unselected.Id, now.AddMinutes(-1), sharedDeadline);
        await SetWindowAsync(inactive.Id, now.AddMinutes(-1), sharedDeadline);
        await SetCategoryActiveAsync(inactiveCategory, false);

        using var response = await SendAsync(HttpMethod.Get, Route, supplierToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = Assert.IsType<SupplierBiddingOpportunityPage>(
            await response.Content.ReadFromJsonAsync<SupplierBiddingOpportunityPage>());
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(1, page.TotalPages);
        Assert.Equal(new[] { mixed.Id, second.Id }, page.Items.Select(item => item.Id).ToArray());
        Assert.All(page.Items, item => Assert.Equal(BiddingRequestStatus.Open, item.Status));
        Assert.Equal(new[] { 2, 4 }, page.Items[0].Items.Select(item => item.Quantity).ToArray());
        Assert.All(page.Items[0].Items, item => Assert.Equal(selectedCategory, item.CategoryId));
        Assert.All(page.Items[0].Items, item => Assert.Equal(expectedCategoryName, item.CategoryName));
        Assert.Equal(mixed.Items[0].Id, page.Items[0].Items[0].Id);
        Assert.Equal(mixed.Items[2].Id, page.Items[0].Items[1].Id);

        var json = await response.Content.ReadAsStringAsync();
        foreach (var field in new[] { "buyerId", "buyerUserId", "email", "phone", "targetBudget", "deliveryLocation", "title", "productName", "specifications", "supplierId" })
            Assert.DoesNotContain($"\"{field}\"", json, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(2, (await ReadPageAsync(supplierToken, "?categoryId=" + selectedCategory)).TotalCount);
        var unselectedPage = await ReadPageAsync(supplierToken, "?categoryId=" + otherCategory);
        Assert.Empty(unselectedPage.Items);
        Assert.Equal(0, unselectedPage.TotalCount);
        Assert.Empty((await ReadPageAsync(supplierToken, "?categoryId=" + inactiveCategory)).Items);
        var firstPage = await ReadPageAsync(supplierToken, "?pageSize=1");
        Assert.Equal(2, firstPage.TotalCount);
        Assert.Equal(2, firstPage.TotalPages);
        Assert.Equal(mixed.Id, Assert.Single(firstPage.Items).Id);
        Assert.Equal(second.Id, Assert.Single((await ReadPageAsync(supplierToken, "?page=2&pageSize=1")).Items).Id);

        foreach (var invalidQuery in new[]
        {
            "?page=0", "?pageSize=0", "?pageSize=101", "?categoryId=0",
            "?page=2147483647&pageSize=100", "?page=bad", "?categoryId=1&categoryId=2"
        })
            await ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Get, Route + invalidQuery, supplierToken);
    }

    [Fact]
    public async Task IncludesStartedScheduledRequestsAndExcludesOtherLifecycleStates()
    {
        var categoryId = await CreateSiblingCategoryAsync("OpportunityLifecycle");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();

        var open = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        var draft = await CreateDraftAsync(buyerToken, Draft(Item(categoryId, 2)));
        var futureScheduled = await PublishAsync(buyerToken,
            Draft(Item(categoryId, 3), DateTimeOffset.UtcNow.AddHours(1)));
        var scheduledNowOpen = await PublishAsync(buyerToken,
            Draft(Item(categoryId, 4), DateTimeOffset.UtcNow.AddHours(1)));
        var closed = await PublishAsync(buyerToken, Draft(Item(categoryId, 5)));
        var cancelled = await PublishAsync(buyerToken, Draft(Item(categoryId, 6)));
        var awarded = await PublishAsync(buyerToken, Draft(Item(categoryId, 7)));
        var expired = await PublishAsync(buyerToken, Draft(Item(categoryId, 8)));

        var now = DateTimeOffset.UtcNow;
        await SetWindowAsync(open.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(futureScheduled.Id, now.AddHours(1), now.AddHours(2));
        await SetWindowAsync(scheduledNowOpen.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(closed.Id, now.AddHours(-2), now.AddMinutes(-1));
        await SetWindowAsync(cancelled.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(awarded.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(expired.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetStatusAsync(cancelled.Id, BiddingRequestStatus.Cancelled, "Buyer cancellation");
        await SetStatusAsync(awarded.Id, BiddingRequestStatus.Awarded);
        await SetStatusAsync(expired.Id, BiddingRequestStatus.Expired);

        var page = await ReadPageAsync(supplierToken);
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(new[] { open.Id, scheduledNowOpen.Id }, page.Items.Select(item => item.Id).ToArray());
        Assert.Equal(BiddingRequestStatus.Open, Assert.Single(page.Items, item => item.Id == scheduledNowOpen.Id).Status);
        Assert.DoesNotContain(page.Items, item => item.Id == draft.Id);
        Assert.DoesNotContain(page.Items, item => item.Id == futureScheduled.Id);
        Assert.DoesNotContain(page.Items, item => item.Id == closed.Id);
        Assert.DoesNotContain(page.Items, item => item.Id == cancelled.Id);
        Assert.DoesNotContain(page.Items, item => item.Id == awarded.Id);
        Assert.DoesNotContain(page.Items, item => item.Id == expired.Id);
    }

    [Fact]
    public async Task EnforcesSupplierRoleApprovalAndCurrentAuthenticationState()
    {
        var approved = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var pending = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var rejected = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Rejected,
            rejectionReason: "Synthetic rejection");
        var inactive = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, isActive: false);
        var approvedToken = fixture.IssueToken(approved.UserId, UserRoles.Supplier);
        var pendingToken = fixture.IssueToken(pending.UserId, UserRoles.Supplier);
        var rejectedToken = fixture.IssueToken(rejected.UserId, UserRoles.Supplier);
        var inactiveToken = fixture.IssueToken(inactive.UserId, UserRoles.Supplier);
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var buyerToken = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
        var adminToken = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);

        await ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Route, null);
        await ExpectAsync(HttpStatusCode.Forbidden, HttpMethod.Get, Route, buyerToken);
        await ExpectAsync(HttpStatusCode.Forbidden, HttpMethod.Get, Route, adminToken);
        await ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Route, pendingToken);
        await ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Route, rejectedToken);
        await ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Route, inactiveToken);
        Assert.Empty((await ReadPageAsync(approvedToken)).Items);

        var locked = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [fixture.RegistrationCategoryId]);
        var lockedToken = fixture.IssueToken(locked.UserId, UserRoles.Supplier);
        await UpdateUserAsync(locked.UserId, user =>
        {
            user.LockoutEnabled = true;
            user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(5);
        });
        await ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Route, lockedToken);

        var revoked = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [fixture.RegistrationCategoryId]);
        var revokedToken = fixture.IssueToken(revoked.UserId, UserRoles.Supplier);
        await UpdateSessionAsync(ReadSessionId(revokedToken), session => session.RevokedAtUtc = DateTime.UtcNow);
        await ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Route, revokedToken);

        var stale = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [fixture.RegistrationCategoryId]);
        var staleToken = fixture.IssueToken(stale.UserId, UserRoles.Supplier);
        await UpdateUserAsync(stale.UserId, user => user.TokenVersion++);
        await ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, Route, staleToken);
    }

    private async Task<int> CreateSiblingCategoryAsync(string label)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var baseCategory = await db.Set<CategoryEntity>().SingleAsync(category => category.Id == fixture.RegistrationCategoryId);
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
        return await db.Set<CategoryEntity>()
            .Where(category => category.Id == categoryId)
            .Select(category => category.Name)
            .SingleAsync();
    }

    private async Task SetCategoryActiveAsync(int categoryId, bool isActive)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var category = await db.Set<CategoryEntity>().SingleAsync(value => value.Id == categoryId);
        category.IsActive = isActive;
        await db.SaveChangesAsync();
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

    private async Task UpdateUserAsync(Guid userId, Action<ApplicationUser> update)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(value => value.Id == userId);
        update(user);
        await db.SaveChangesAsync();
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
        Title = "Private buyer title Alex Example",
        DeliveryLocation = "99 Private Road, Colombo",
        TargetBudget = 50000,
        RequestedStartAtUtc = requestedStart,
        Items = items
    };

    private static BiddingRequestItemInput Item(int categoryId, int quantity) => new()
    {
        CategoryId = categoryId,
        ProductName = "Private description Model XYZ",
        Quantity = quantity,
        Specifications = "Private specification owned by buyer",
        TargetBudget = 1234
    };

    private async Task<string> NewBuyerTokenAsync()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        return fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
    }

    private async Task<SupplierBiddingOpportunityPage> ReadPageAsync(string token, string query = "") =>
        await ReadAsync<SupplierBiddingOpportunityPage>(HttpStatusCode.OK, HttpMethod.Get, Route + query, token);

    private async Task<T> ReadAsync<T>(HttpStatusCode expected, HttpMethod method,
        string path, string? token, object? body = null)
    {
        using var response = await SendAsync(method, path, token, body);
        Assert.Equal(expected, response.StatusCode);
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }

    private async Task ExpectAsync(HttpStatusCode expected, HttpMethod method, string path, string? token)
    {
        using var response = await SendAsync(method, path, token);
        Assert.Equal(expected, response.StatusCode);
    }

    private async Task<HttpResponseMessage> SendAsync(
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