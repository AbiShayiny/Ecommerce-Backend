using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Category;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class AdminSupplierEndpointsIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task PendingApprovalAndRejectionResponsesExcludeRawNicAndResidentialAddress()
    {
        var approved = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var rejected = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);

        using (var pendingResponse = await GetAdminAsync("/api/admin/suppliers/pending"))
        {
            Assert.Equal(HttpStatusCode.OK, pendingResponse.StatusCode);
            var body = await pendingResponse.Content.ReadAsStringAsync();
            AssertNoSensitiveManagementFields(body);
            Assert.Contains(approved.Email, body, StringComparison.Ordinal);
            Assert.Contains("Synthetic Test Owner", body, StringComparison.Ordinal);
            Assert.Contains("0770000000", body, StringComparison.Ordinal);
        }

        using (var approveResponse = await PostWithAdminAsync(
            $"/api/admin/suppliers/{approved.SupplierId}/approve", new StringContent(string.Empty)))
        {
            Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
            AssertNoSensitiveManagementFields(await approveResponse.Content.ReadAsStringAsync());
        }

        using (var rejectResponse = await PostWithAdminAsync(
            $"/api/admin/suppliers/{rejected.SupplierId}/reject",
            JsonContent.Create(new RejectSupplierRequest { RejectionReason = "Synthetic review reason." })))
        {
            Assert.Equal(HttpStatusCode.OK, rejectResponse.StatusCode);
            var body = await rejectResponse.Content.ReadAsStringAsync();
            AssertNoSensitiveManagementFields(body);
            Assert.Contains("Synthetic review reason.", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AdminListAppliesSearchFiltersAndStableOrdering()
    {
        var first = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var second = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, isActive: false);
        var rejected = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Rejected);
        const string sameBusinessName = "Phase7 Equal Name Synthetic";
        await SetBusinessNameAsync(first.SupplierId, sameBusinessName);
        await SetBusinessNameAsync(second.SupplierId, sameBusinessName);

        using (var byName = await GetAdminListAsync($"businessName={Encode("  " + sameBusinessName + "  ")}"))
        {
            Assert.Equal(HttpStatusCode.OK, byName.StatusCode);
            var result = await byName.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Equal(2, result!.TotalCount);
            Assert.Equal(new[] { first.SupplierId, second.SupplierId }, result.Items.Select(item => item.Id));
        }

        using (var byEmail = await GetAdminListAsync($"accountEmail={Encode(first.Email)}"))
        {
            var result = await byEmail.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Equal(first.SupplierId, Assert.Single(result!.Items).Id);
        }

        using (var combined = await GetAdminListAsync(
            $"businessName={Encode(sameBusinessName)}&accountEmail={Encode(second.Email)}&approvalStatus=Approved&isActive=false"))
        {
            var result = await combined.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Equal(second.SupplierId, Assert.Single(result!.Items).Id);
            Assert.Equal(1, result.TotalCount);
        }

        using (var statusFilter = await GetAdminListAsync(
            $"accountEmail={Encode(rejected.Email)}&approvalStatus=Rejected"))
        {
            var result = await statusFilter.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Equal(SupplierApprovalStatus.Rejected, Assert.Single(result!.Items).ApprovalStatus);
        }

        using (var activityFilter = await GetAdminListAsync(
            $"businessName={Encode(sameBusinessName)}&isActive=true"))
        {
            var result = await activityFilter.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Equal(first.SupplierId, Assert.Single(result!.Items).Id);
        }
    }

    [Fact]
    public async Task PaginationUsesDefaultsCapsPageSizeAndReturnsEmptyOutOfRangePages()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);

        using (var defaults = await GetAdminListAsync($"accountEmail={Encode(supplier.Email)}"))
        {
            Assert.Equal(HttpStatusCode.OK, defaults.StatusCode);
            var result = await defaults.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Equal(1, result!.Page);
            Assert.Equal(20, result.PageSize);
            Assert.Equal(1, result.TotalCount);
            Assert.Equal(1, result.TotalPages);
        }

        using (var maximum = await GetAdminListAsync("pageSize=100"))
        {
            Assert.Equal(HttpStatusCode.OK, maximum.StatusCode);
            var result = await maximum.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Equal(100, result!.PageSize);
            Assert.True(result.Items.Count <= 100);
        }

        using (var beyond = await GetAdminListAsync(
            $"page=2&pageSize=1&accountEmail={Encode(supplier.Email)}"))
        {
            Assert.Equal(HttpStatusCode.OK, beyond.StatusCode);
            var result = await beyond.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Empty(result!.Items);
            Assert.Equal(1, result.TotalCount);
            Assert.True(result.HasPreviousPage);
            Assert.False(result.HasNextPage);
        }

        using (var empty = await GetAdminListAsync("businessName=No%20Such%20Supplier%20Phase%207"))
        {
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
            var result = await empty.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Empty(result!.Items);
            Assert.Equal(0, result.TotalCount);
            Assert.Equal(0, result.TotalPages);
        }
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=-1")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("approvalStatus=999")]
    [InlineData("approvalStatus=0")]
    [InlineData("isActive=not-a-bool")]
    [InlineData("page=2147483647&pageSize=100")]
    public async Task InvalidListQueryReturnsBadRequest(string query)
    {
        using var response = await GetAdminListAsync(query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SearchValuesAreTrimmedAndLimitedToOneHundredCharacters()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        using (var trimmed = await GetAdminListAsync($"accountEmail={Encode("  " + supplier.Email + "  ")}"))
        {
            Assert.Equal(HttpStatusCode.OK, trimmed.StatusCode);
            var result = await trimmed.Content.ReadFromJsonAsync<AdminSupplierListResponse>();
            Assert.Equal(supplier.SupplierId, Assert.Single(result!.Items).Id);
        }

        using var tooLong = await GetAdminListAsync("businessName=" + new string('a', 101));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task DetailsMapBusinessAccountCategoryAndReviewDataWithoutSensitiveFields()
    {
        var supplier = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Pending, categoryIds: [fixture.RegistrationCategoryId]);
        const string rejectionReason = "Synthetic Phase 7 review reason.";
        using (var reject = await PostWithAdminAsync(
            $"/api/admin/suppliers/{supplier.SupplierId}/reject",
            JsonContent.Create(new RejectSupplierRequest { RejectionReason = rejectionReason })))
        {
            Assert.Equal(HttpStatusCode.OK, reject.StatusCode);
        }

        using (var approve = await PostWithAdminAsync(
            $"/api/admin/suppliers/{supplier.SupplierId}/approve", new StringContent(string.Empty)))
        {
            Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        }

        using var response = await GetAdminAsync($"/api/admin/suppliers/{supplier.SupplierId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        var details = await response.Content.ReadFromJsonAsync<AdminSupplierDetailsResponse>();
        Assert.NotNull(details);
        Assert.Equal(supplier.SupplierId, details.Id);
        Assert.Equal(supplier.Email, details.AccountEmail);
        Assert.True(details.IsActive);
        Assert.Equal(SupplierApprovalStatus.Approved, details.ApprovalStatus);
        Assert.Null(details.RejectionReason);
        Assert.Equal("Synthetic Test Owner", details.OwnerContactName);
        Assert.Equal("0770000000", details.OwnerMobileNumber);
        Assert.Contains(details.SelectedCategories, category => category.CategoryId == fixture.RegistrationCategoryId);
        Assert.Equal(2, details.ReviewHistory.Count);
        Assert.Equal(SupplierApprovalStatus.Pending, details.ReviewHistory[0].PreviousApprovalStatus);
        Assert.Equal(SupplierApprovalStatus.Rejected, details.ReviewHistory[0].ResultingApprovalStatus);
        Assert.Equal(rejectionReason, details.ReviewHistory[0].RejectionReason);
        Assert.Equal(SupplierApprovalStatus.Rejected, details.ReviewHistory[1].PreviousApprovalStatus);
        Assert.Equal(SupplierApprovalStatus.Approved, details.ReviewHistory[1].ResultingApprovalStatus);
        Assert.All(details.ReviewHistory, review =>
        {
            Assert.Equal(fixture.AdminUserId, review.ReviewedByAdminId);
            Assert.Equal(DateTimeKind.Utc, review.ReviewedAtUtc.Kind);
        });
        Assert.DoesNotContain("199001234567", body, StringComparison.Ordinal);
        Assert.DoesNotContain("2 Synthetic Test Street", body, StringComparison.Ordinal);
        Assert.DoesNotContain("storageKey", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("applicationUserId", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ownerNicNumber", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ownerResidentialAddress", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MissingSupplierDetailsReturns404()
    {
        using var response = await GetAdminAsync("/api/admin/suppliers/2147483647");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task NewRoutesRetainAdminAuthorization()
    {
        using (var list = await fixture.Client.GetAsync("/api/admin/suppliers"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        }

        using (var details = await fixture.Client.GetAsync("/api/admin/suppliers/1"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, details.StatusCode);
        }

        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var buyerToken = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
        using (var list = await GetWithBearerAsync("/api/admin/suppliers", buyerToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        }

        using (var details = await GetWithBearerAsync("/api/admin/suppliers/1", buyerToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, details.StatusCode);
        }
    }

    [Fact]
    public async Task ListAndDetailsUseBoundedDatabaseQueryCounts()
    {
        var sparse = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var populated = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        await SeedRelatedAdminDetailsAsync(populated.SupplierId);

        await using var scope = fixture.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<ISupplierRepository>();

        fixture.CommandInterceptor.ResetQueryCount();
        var list = await repository.GetAdminPageAsync(new AdminSupplierListQuery
        {
            Page = 1,
            PageSize = 10
        }, default);
        Assert.True(list.TotalCount >= 2);
        Assert.Equal(2, fixture.CommandInterceptor.QueryCount);

        fixture.CommandInterceptor.ResetQueryCount();
        var sparseDetails = await repository.GetAdminDetailsAsync(sparse.SupplierId, default);
        Assert.NotNull(sparseDetails);
        Assert.Equal(3, fixture.CommandInterceptor.QueryCount);

        fixture.CommandInterceptor.ResetQueryCount();
        var populatedDetails = await repository.GetAdminDetailsAsync(populated.SupplierId, default);
        Assert.NotNull(populatedDetails);
        Assert.Equal(3, populatedDetails.SelectedCategories.Count);
        Assert.Equal(2, populatedDetails.ReviewHistory.Count);
        Assert.Equal(3, fixture.CommandInterceptor.QueryCount);
    }

    private async Task SeedRelatedAdminDetailsAsync(int supplierId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var categories = Enumerable.Range(0, 3).Select(index => new Category
        {
            Name = $"Phase 7 query count category {Guid.NewGuid():N}",
            Description = $"Synthetic category {index}",
            IsActive = index != 1
        }).ToArray();
        await db.Set<Category>().AddRangeAsync(categories);
        await db.SaveChangesAsync();
        await db.Set<SupplierCategory>().AddRangeAsync(categories.Select(category => new SupplierCategory
        {
            SupplierId = supplierId,
            CategoryId = category.Id
        }));

        var reviewedAtUtc = DateTime.UtcNow.AddMinutes(-1);
        await db.Set<SupplierReviewHistory>().AddRangeAsync(
            SupplierReviewHistory.Create(supplierId, SupplierApprovalStatus.Pending,
                SupplierApprovalStatus.Rejected, "Synthetic historical reason.", fixture.AdminUserId, reviewedAtUtc),
            SupplierReviewHistory.Create(supplierId, SupplierApprovalStatus.Rejected,
                SupplierApprovalStatus.Approved, null, fixture.AdminUserId, reviewedAtUtc));
        await db.SaveChangesAsync();
    }

    private async Task SetBusinessNameAsync(int supplierId, string name)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var supplier = await db.Set<SupplierEntity>().SingleAsync(candidate => candidate.Id == supplierId);
        supplier.BusinessName = name;
        await db.SaveChangesAsync();
    }

    private Task<HttpResponseMessage> GetAdminListAsync(string query) =>
        GetAdminAsync("/api/admin/suppliers" + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query));

    private async Task<HttpResponseMessage> GetAdminAsync(string path) =>
        await GetWithBearerAsync(path, fixture.AdminAccessToken);

    private async Task<HttpResponseMessage> GetWithBearerAsync(string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await fixture.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> PostWithAdminAsync(string path, HttpContent content)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = content
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
        return await fixture.Client.SendAsync(request);
    }

    private static string Encode(string value) => Uri.EscapeDataString(value);

    private static void AssertNoSensitiveManagementFields(string body)
    {
        Assert.DoesNotContain("ownerNicNumber", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ownerResidentialAddress", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("199001234567", body, StringComparison.Ordinal);
        Assert.DoesNotContain("2 Synthetic Test Street", body, StringComparison.Ordinal);
        Assert.DoesNotContain("storageKey", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("filePath", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
    }
}
