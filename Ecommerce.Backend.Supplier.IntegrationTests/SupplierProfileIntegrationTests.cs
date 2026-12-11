using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierProfileIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task GetReturnsOnlyAuthenticatedSuppliersProfileAndStrongETag()
    {
        var owner = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Approved, categoryIds: [fixture.RegistrationCategoryId]);
        var other = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token = fixture.IssueToken(owner.UserId, UserRoles.Supplier);

        using var response = await GetWithBearerAsync(
            $"/api/supplier/profile?supplierId={other.SupplierId}", token, origin: "https://integration.test");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.ETag is { IsWeak: false });
        Assert.Equal(8, Convert.FromBase64String(response.Headers.ETag!.Tag.Trim('"')).Length);
        Assert.Contains("https://integration.test", response.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.Contains("ETag", response.Headers.GetValues("Access-Control-Expose-Headers"));

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Synthetic Business", body, StringComparison.Ordinal);
        Assert.DoesNotContain("199001234567", body, StringComparison.Ordinal);
        Assert.DoesNotContain("OwnerNicNumber", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ApplicationUserId", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StorageKey", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Path", body, StringComparison.OrdinalIgnoreCase);
        using (var json = JsonDocument.Parse(body))
        {
            Assert.False(json.RootElement.TryGetProperty("supplierId", out _));
            Assert.False(json.RootElement.TryGetProperty("applicationUserId", out _));
        }

        var profile = await response.Content.ReadFromJsonAsync<SupplierProfileResponse>();
        Assert.NotNull(profile);
        Assert.StartsWith("Synthetic Business", profile.BusinessName, StringComparison.Ordinal);
        Assert.Equal("Synthetic Test Owner", profile.OwnerContactName);
        var ownerProfile = await LoadSupplierAsync(owner.SupplierId);
        var otherProfile = await LoadSupplierAsync(other.SupplierId);
        Assert.Equal(ownerProfile.BusinessName, profile.BusinessName);
        Assert.NotEqual(otherProfile.BusinessName, profile.BusinessName);
    }

    [Fact]
    public async Task PutPersistsEditableFieldsOnlyAndLeavesCategoriesAndProtectedFieldsUnchanged()
    {
        var owner = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Approved, categoryIds: [fixture.RegistrationCategoryId]);
        var other = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token = fixture.IssueToken(owner.UserId, UserRoles.Supplier);
        var original = await LoadSupplierAsync(owner.SupplierId);
        var otherOriginal = await LoadSupplierAsync(other.SupplierId);
        using var get = await GetWithBearerAsync("/api/supplier/profile", token);
        var etag = get.Headers.ETag!.ToString();

        using var response = await PutWithBearerAsync(
            "/api/supplier/profile?supplierId=" + other.SupplierId,
            token, etag, UpdateRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.NotEqual(etag, response.Headers.ETag!.ToString());
        var responseProfile = await response.Content.ReadFromJsonAsync<SupplierProfileResponse>();
        Assert.Equal("0771234567", responseProfile!.Phone);
        Assert.Equal("Galle", responseProfile.District);

        var updated = await LoadSupplierAsync(owner.SupplierId);
        var untouchedOther = await LoadSupplierAsync(other.SupplierId);
        Assert.Equal("0771234567", updated.Phone);
        Assert.Equal("Galle", updated.District);
        Assert.Equal("Profile updated by synthetic integration test.", updated.CompanyDescription);
        Assert.Equal("profile@example.test", updated.BusinessOfficialMail);
        Assert.Equal("9 Updated Street", updated.BusinessAddress);
        Assert.Equal("Galle", updated.CityOrTown);
        Assert.Equal("10 Updated Home Street", updated.OwnerResidentialAddress);
        Assert.Equal(original.BusinessName, updated.BusinessName);
        Assert.Equal(original.OwnerContactName, updated.OwnerContactName);
        Assert.Equal(original.BusinessRegistrationNumber, updated.BusinessRegistrationNumber);
        Assert.Equal(original.BusinessType, updated.BusinessType);
        Assert.Equal(original.OwnerNicNumber, updated.OwnerNicNumber);
        Assert.Equal(original.OwnerMobileNumber, updated.OwnerMobileNumber);
        Assert.Equal(original.ApplicationUserId, updated.ApplicationUserId);
        Assert.Equal(SupplierApprovalStatus.Approved, updated.ApprovalStatus);
        Assert.Equal(original.RejectionReason, updated.RejectionReason);
        Assert.Equal(otherOriginal.Phone, untouchedOther.Phone);

        using var categories = await GetWithBearerAsync("/api/supplier/categories", token);
        Assert.Equal(HttpStatusCode.OK, categories.StatusCode);
        var categoryResponse = await categories.Content.ReadFromJsonAsync<SupplierCategoryResponse>();
        Assert.Contains(fixture.RegistrationCategoryId, categoryResponse!.CategoryIds);
    }

    [Fact]
    public async Task ProtectedAndUnknownRequestPropertiesAreRejectedWithoutPersistence()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        using var get = await GetWithBearerAsync("/api/supplier/profile", token);
        var etag = get.Headers.ETag!.ToString();
        var original = await LoadSupplierAsync(supplier.SupplierId);
        var json = """
            {
              "phone":"0771234567",
              "district":"Galle",
              "companyDescription":"Changed",
              "businessOfficialMail":"profile@example.test",
              "businessAddress":"9 Updated Street",
              "cityOrTown":"Galle",
              "ownerResidentialAddress":"10 Updated Home Street",
              "approvalStatus":2,
              "rowVersion":"AQIDBAUGBwg=",
              "supplierId":99999
            }
            """;

        using var response = await PutRawWithBearerAsync("/api/supplier/profile", token, etag, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var persisted = await LoadSupplierAsync(supplier.SupplierId);
        Assert.Equal(original.Phone, persisted.Phone);
        Assert.Equal(original.ApprovalStatus, persisted.ApprovalStatus);
    }

    [Fact]
    public async Task MissingIfMatchReturns428AndMalformedWeakWildcardOrMultipleTagsReturn400()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        using (var missing = await PutWithoutIfMatchAsync("/api/supplier/profile", token, UpdateRequest()))
        {
            Assert.Equal((HttpStatusCode)428, missing.StatusCode);
        }

        string[] malformed =
        [
            "not-an-etag",
            "W/\"AQIDBAUGBwg=\"",
            "*",
            "\"AQID\"",
            "\"AQIDBAUGBwg=\", \"AQIDBAUGBwg=\""
        ];
        foreach (var value in malformed)
        {
            using var response = await PutWithBearerAsync("/api/supplier/profile", token, value, UpdateRequest());
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task MissingRequiredFieldsInvalidEmailAndOverlongValuesReturn400()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        using var get = await GetWithBearerAsync("/api/supplier/profile", token);
        var etag = get.Headers.ETag!.ToString();
        const string missingRequiredField = """{"district":"Colombo","businessOfficialMail":"test@example.test","businessAddress":"A","cityOrTown":"B","ownerResidentialAddress":"C"}""";

        using (var missing = await PutRawWithBearerAsync("/api/supplier/profile", token, etag, missingRequiredField))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        }

        var badEmail = UpdateRequest();
        var emailPayload = JsonSerializer.Serialize(new
        {
            badEmail.Phone,
            badEmail.District,
            badEmail.CompanyDescription,
            BusinessOfficialMail = "invalid-email",
            badEmail.BusinessAddress,
            badEmail.CityOrTown,
            badEmail.OwnerResidentialAddress
        });
        using (var invalid = await PutRawWithBearerAsync("/api/supplier/profile", token, etag, emailPayload))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        var longPayload = JsonSerializer.Serialize(new
        {
            Phone = new string('1', 33),
            District = "Galle",
            BusinessOfficialMail = "test@example.test",
            BusinessAddress = "A",
            CityOrTown = "B",
            OwnerResidentialAddress = "C"
        });
        using (var tooLong = await PutRawWithBearerAsync("/api/supplier/profile", token, etag, longPayload))
        {
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        }
    }

    [Fact]
    public async Task StaleAndConcurrentPutsReturn412AndOnlyOneUpdatePersists()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        using var get = await GetWithBearerAsync("/api/supplier/profile", token);
        var etag = get.Headers.ETag!.ToString();

        using (var updated = await PutWithBearerAsync("/api/supplier/profile", token, etag, UpdateRequest()))
        {
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        }

        using (var stale = await PutWithBearerAsync("/api/supplier/profile", token, etag, UpdateRequest("0771111111")))
        {
            Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        }

        var concurrentSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var concurrentToken = fixture.IssueToken(concurrentSupplier.UserId, UserRoles.Supplier);
        using var concurrentGet = await GetWithBearerAsync("/api/supplier/profile", concurrentToken);
        var concurrentEtag = concurrentGet.Headers.ETag!.ToString();
        fixture.SupplierProfileConcurrencyInterceptor.Arm(concurrentSupplier.SupplierId);
        try
        {
            using var firstRequest = AuthorizedPut(
                "/api/supplier/profile", concurrentToken, concurrentEtag, UpdateRequest("0772222222"));
            using var secondRequest = AuthorizedPut(
                "/api/supplier/profile", concurrentToken, concurrentEtag, UpdateRequest("0773333333"));
            var responses = await Task.WhenAll(
                fixture.Client.SendAsync(firstRequest),
                fixture.Client.SendAsync(secondRequest));
            using var first = responses[0];
            using var second = responses[1];
            var statuses = new[] { first.StatusCode, second.StatusCode };
            Assert.Single(statuses, status => status == HttpStatusCode.OK);
            Assert.Single(statuses, status => status == HttpStatusCode.PreconditionFailed);
            Assert.Equal(2, fixture.SupplierProfileConcurrencyInterceptor.Arrivals);
        }
        finally
        {
            fixture.SupplierProfileConcurrencyInterceptor.Disarm();
        }
    }

    [Fact]
    public async Task NoOpUpdateKeepsETagAndSupplierEligibilityIsEnforced()
    {
        var approved = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token = fixture.IssueToken(approved.UserId, UserRoles.Supplier);
        using var get = await GetWithBearerAsync("/api/supplier/profile", token);
        var profile = await get.Content.ReadFromJsonAsync<SupplierProfileResponse>();
        var etag = get.Headers.ETag!.ToString();
        var noOp = new UpdateSupplierProfileRequest
        {
            Phone = profile!.Phone,
            District = profile.District,
            CompanyDescription = profile.CompanyDescription,
            BusinessOfficialMail = profile.BusinessOfficialMail!,
            BusinessAddress = profile.BusinessAddress,
            CityOrTown = profile.CityOrTown!,
            OwnerResidentialAddress = profile.OwnerResidentialAddress!
        };

        using (var noOpResponse = await PutWithBearerAsync("/api/supplier/profile", token, etag, noOp))
        {
            Assert.Equal(HttpStatusCode.OK, noOpResponse.StatusCode);
            Assert.Equal(etag, noOpResponse.Headers.ETag!.ToString());
        }

        var pending = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var rejected = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Rejected);
        var inactive = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, isActive: false);
        foreach (var ineligible in new[] { pending, rejected, inactive })
        {
            var ineligibleToken = fixture.IssueToken(ineligible.UserId, UserRoles.Supplier);
            using var denied = await GetWithBearerAsync("/api/supplier/profile", ineligibleToken);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            using var deniedUpdate = await PutWithBearerAsync(
                "/api/supplier/profile", ineligibleToken, "\"AQIDBAUGBwg=\"", UpdateRequest());
            Assert.Equal(HttpStatusCode.Unauthorized, deniedUpdate.StatusCode);
        }

        using var unauthenticated = await fixture.Client.GetAsync("/api/supplier/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);

        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        using var forbidden = await GetWithBearerAsync(
            "/api/supplier/profile", fixture.IssueToken(buyer.UserId, UserRoles.Buyer));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var forbiddenUpdate = await PutWithBearerAsync(
            "/api/supplier/profile", fixture.IssueToken(buyer.UserId, UserRoles.Buyer),
            "\"AQIDBAUGBwg=\"", UpdateRequest());
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenUpdate.StatusCode);
    }

    [Fact]
    public async Task AngularCorsPreflightAllowsIfMatchAndExposesETag()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/supplier/profile");
        request.Headers.Add("Origin", "https://integration.test");
        request.Headers.Add("Access-Control-Request-Method", "PUT");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type,if-match");

        using var response = await fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains(
            "If-Match",
            response.Headers.GetValues("Access-Control-Allow-Headers")
                .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries)),
            StringComparer.OrdinalIgnoreCase);
        Assert.Contains(
            "PUT",
            response.Headers.GetValues("Access-Control-Allow-Methods")
                .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries)),
            StringComparer.OrdinalIgnoreCase);
    }

    private async Task<SupplierEntity> LoadSupplierAsync(int supplierId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<SupplierEntity>().AsNoTracking().SingleAsync(row => row.Id == supplierId);
    }

    private async Task<HttpResponseMessage> GetWithBearerAsync(string path, string token, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> PutWithBearerAsync(
        string path, string token, string etag, UpdateSupplierProfileRequest request)
    {
        using var message = AuthorizedPut(path, token, etag, request);
        return await fixture.Client.SendAsync(message);
    }

    private async Task<HttpResponseMessage> PutWithoutIfMatchAsync(
        string path, string token, UpdateSupplierProfileRequest request)
    {
        var message = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(request) };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using (message)
        {
            return await fixture.Client.SendAsync(message);
        }
    }

    private async Task<HttpResponseMessage> PutRawWithBearerAsync(string path, string token, string etag, string json)
    {
        var message = new HttpRequestMessage(HttpMethod.Put, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        message.Headers.TryAddWithoutValidation("If-Match", etag);
        using (message)
        {
            return await fixture.Client.SendAsync(message);
        }
    }

    private static HttpRequestMessage AuthorizedPut(
        string path, string token, string etag, UpdateSupplierProfileRequest request)
    {
        var message = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(request) };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        message.Headers.TryAddWithoutValidation("If-Match", etag);
        return message;
    }

    private static UpdateSupplierProfileRequest UpdateRequest(string phone = "0771234567") => new()
    {
        Phone = phone,
        District = "Galle",
        CompanyDescription = "Profile updated by synthetic integration test.",
        BusinessOfficialMail = "profile@example.test",
        BusinessAddress = "9 Updated Street",
        CityOrTown = "Galle",
        OwnerResidentialAddress = "10 Updated Home Street"
    };

    [Fact]
    public async Task LegacyProfileReturnsNullForFieldsWithoutHistoricalData()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var stored = await db.Set<SupplierEntity>().SingleAsync(row => row.Id == supplier.SupplierId);
            stored.BusinessOfficialMail = null;
            stored.CityOrTown = null;
            stored.OwnerResidentialAddress = null;
            await db.SaveChangesAsync();
        }

        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        using var response = await GetWithBearerAsync("/api/supplier/profile", token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var profile = json.RootElement;
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("businessOfficialMail").ValueKind);
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("cityOrTown").ValueKind);
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("ownerResidentialAddress").ValueKind);
    }
}
