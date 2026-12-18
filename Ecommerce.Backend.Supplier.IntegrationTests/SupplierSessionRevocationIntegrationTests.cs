using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Supplier.IntegrationTests;

public sealed class SupplierSessionRevocationIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string TrustedOrigin = "https://integration.test";
    private const string RefreshCookieName = "__Host-refresh";

    [Fact]
    public async Task SupplierLoginRotationAndLogoutRevokeSession()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var login = await LoginSupplierAsync(supplier.Email, supplier.Password);
        using var rotated = await RefreshAsync(login.RefreshCookie);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var replacement = ExtractRefreshCookie(rotated);
        Assert.NotEqual(login.RefreshCookie, replacement);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        AddTrustedSessionHeaders(request);
        request.Headers.TryAddWithoutValidation("Cookie", replacement);
        using var logout = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var rejected = await RefreshAsync(replacement);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        using var invalid = await RefreshAsync("__Host-refresh=invalid");
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
    }

    [Fact]
    public async Task DeactivationRevokesAccessAndRefreshCredentialsAcrossReactivation()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var original = await LoginSupplierAsync(supplier.Email, supplier.Password);

        Assert.Equal(UserRoles.Supplier, original.Login.Role);
        using (var initialAccess = await GetProfileAsync(original.Login.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, initialAccess.StatusCode);
        }

        using (var deactivate = await SetAccountActivityAsync(supplier.UserId, isActive: false))
        {
            Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        }
        await AssertCredentialsDeniedAsync(original);

        using (var reactivate = await SetAccountActivityAsync(supplier.UserId, isActive: true))
        {
            Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        }
        await AssertCredentialsDeniedAsync(original);

        var reauthenticated = await LoginSupplierAsync(supplier.Email, supplier.Password);
        Assert.NotEqual(original.RefreshCookie, reauthenticated.RefreshCookie);
        using (var freshAccess = await GetProfileAsync(reauthenticated.Login.AccessToken))
        {
            Assert.Equal(HttpStatusCode.OK, freshAccess.StatusCode);
        }

        using (var rotatedRefresh = await RefreshAsync(reauthenticated.RefreshCookie))
        {
            Assert.Equal(HttpStatusCode.OK, rotatedRefresh.StatusCode);
            var rotatedLogin = await rotatedRefresh.Content.ReadFromJsonAsync<LoginResponse>();
            Assert.NotNull(rotatedLogin);
            using var rotatedAccess = await GetProfileAsync(rotatedLogin.AccessToken);
            Assert.Equal(HttpStatusCode.OK, rotatedAccess.StatusCode);
            var rotatedCookie = ExtractRefreshCookie(rotatedRefresh);
            Assert.NotEqual(reauthenticated.RefreshCookie, rotatedCookie);
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var stored = await db.Set<SupplierEntity>().SingleAsync(row => row.Id == supplier.SupplierId);
        var account = await db.Users.SingleAsync(user => user.Id == supplier.UserId);
        Assert.Equal(SupplierApprovalStatus.Approved, stored.ApprovalStatus);
        Assert.True(account.IsActive);
    }

    private async Task<(LoginResponse Login, string RefreshCookie)> LoginSupplierAsync(string email, string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/supplier/login");
        AddTrustedSessionHeaders(request);
        request.Content = JsonContent.Create(new LoginRequest { Email = email, Password = password });

        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(login);
        return (login, ExtractRefreshCookie(response));
    }

    private async Task<HttpResponseMessage> SetAccountActivityAsync(Guid userId, bool isActive)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Put, $"/api/admin/users/{userId:D}/account-status")
        {
            Content = JsonContent.Create(new AdminAccountStatusRequest
            {
                IsActive = isActive,
                Reason = isActive ? null : "Synthetic integration deactivation."
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.AdminAccessToken);
        return await fixture.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> GetProfileAsync(string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/supplier/profile");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await fixture.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> RefreshAsync(string refreshCookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        AddTrustedSessionHeaders(request);
        request.Headers.TryAddWithoutValidation("Cookie", refreshCookie);
        return await fixture.Client.SendAsync(request);
    }

    private async Task AssertCredentialsDeniedAsync((LoginResponse Login, string RefreshCookie) credentials)
    {
        using var access = await GetProfileAsync(credentials.Login.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, access.StatusCode);

        using var refresh = await RefreshAsync(credentials.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    private static string ExtractRefreshCookie(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var headers));
        var refreshHeader = Assert.Single(headers!, header =>
            header.StartsWith(RefreshCookieName + "=", StringComparison.Ordinal));
        return refreshHeader.Split(';', 2)[0];
    }

    private static void AddTrustedSessionHeaders(HttpRequestMessage request)
    {
        request.Headers.Add("Origin", TrustedOrigin);
        request.Headers.Add("X-CSRF-Protection", "1");
    }
}
