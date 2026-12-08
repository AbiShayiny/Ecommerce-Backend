using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BuyerPasswordSessionIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string Password = "SyntheticBuyerPassword-2026!";
    private const string Origin = "https://integration.test";

    [Fact]
    public async Task BuyerPasswordSessionRefreshRotatesCookieAndPreservesAuthorization()
    {
        var buyer = await CreateBuyerAsync();
        var session = await LoginAsync(buyer.Email);
        Assert.Equal(buyer.UserId, session.Login.UserId);
        Assert.Equal(UserRoles.Buyer, session.Login.Role);
        await AssertAccessAsync(session.Login.AccessToken, HttpStatusCode.OK);
        using var refresh = await RefreshAsync(session.Cookie);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var json = await refresh.Content.ReadAsStringAsync();
        var rotated = ExtractCookie(refresh);
        Assert.NotEqual(session.Cookie, rotated);
        Assert.DoesNotContain(session.Cookie.Split('=')[1], json, StringComparison.Ordinal);
        Assert.DoesNotContain(rotated.Split('=')[1], json, StringComparison.Ordinal);
        Assert.DoesNotContain("refreshCredential", json, StringComparison.OrdinalIgnoreCase);
        var login = System.Text.Json.JsonSerializer.Deserialize<LoginResponse>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.NotNull(login);
        Assert.Equal(buyer.UserId, login.UserId);
        Assert.Equal(UserRoles.Buyer, login.Role);
        await AssertAccessAsync(login.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task BuyerPasswordSessionReplayRevokesOnlyTheAffectedSession()
    {
        var buyer = await CreateBuyerAsync();
        var session = await LoginAsync(buyer.Email);
        var other = await LoginAsync(buyer.Email);
        using var refresh = await RefreshAsync(session.Cookie);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var rotated = ExtractCookie(refresh);
        using var replay = await RefreshAsync(session.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        await AssertRevokedAsync(session, rotated, 2);
        await AssertAccessAsync(other.Login.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task BuyerPasswordSessionConcurrentRefreshDetectsReuse()
    {
        var buyer = await CreateBuyerAsync();
        var session = await LoginAsync(buyer.Email);
        var responses = await Task.WhenAll(RefreshAsync(session.Cookie), RefreshAsync(session.Cookie));
        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Unauthorized);
            var rotated = ExtractCookie(responses.Single(r => r.StatusCode == HttpStatusCode.OK));
            await AssertRevokedAsync(session, rotated, 2);
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    [Fact]
    public async Task BuyerPasswordSessionLogoutClearsCookieAndRevokesOnlyItsSession()
    {
        var buyer = await CreateBuyerAsync();
        var session = await LoginAsync(buyer.Email);
        var other = await LoginAsync(buyer.Email);
        await AssertAccessAsync(session.Login.AccessToken, HttpStatusCode.OK);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        Trusted(request);
        request.Headers.Add("Cookie", session.Cookie);
        using var logout = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var cleared = Assert.Single(logout.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("__Host-refresh=;", cleared, StringComparison.Ordinal);
        Assert.Contains("expires=", cleared, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cleared, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cleared, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cleared, StringComparison.OrdinalIgnoreCase);
        await AssertRevokedAsync(session, session.Cookie, 1);
        await AssertAccessAsync(other.Login.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task BuyerLoginEnforcesOriginCsrfHttpsAndRoleAuthorization()
    {
        var buyer = await CreateBuyerAsync();
        foreach (var (origin, csrf, uri, expected) in new[]
        {
            ((string?)null, "1", "/api/auth/login", HttpStatusCode.Forbidden),
            ("https://untrusted.test", "1", "/api/auth/login", HttpStatusCode.Forbidden),
            (Origin, (string?)null, "/api/auth/login", HttpStatusCode.Forbidden),
            (Origin, "0", "/api/auth/login", HttpStatusCode.Forbidden),
            (Origin, "1", "http://localhost/api/auth/login", HttpStatusCode.BadRequest)
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(new { email = buyer.Email, password = Password }) };
            if (origin is not null) request.Headers.Add("Origin", origin);
            if (csrf is not null) request.Headers.Add("X-CSRF-Protection", csrf);
            using var response = await fixture.Client.SendAsync(request);
            Assert.Equal(expected, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.AuthSessions.AnyAsync(s => s.UserId == buyer.UserId));
        }
        var session = await LoginAsync(buyer.Email);
        foreach (var path in new[] { "/api/supplier/profile", $"/api/admin/users/{buyer.UserId:D}" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Login.AccessToken);
            using var response = await fixture.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    private async Task<(Guid UserId, string Email)> CreateBuyerAsync()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer, password: Password);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Buyers.Add(new Buyer { ApplicationUserId = buyer.UserId, FullName = "Synthetic Buyer" });
        await db.SaveChangesAsync();
        return buyer;
    }

    private async Task<(LoginResponse Login, string Cookie)> LoginAsync(string email)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email, password = Password }) };
        Trusted(request);
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        var cookie = ExtractCookie(response);
        Assert.DoesNotContain(cookie.Split('=')[1], json, StringComparison.Ordinal);
        var header = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("secure", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", header, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", header, StringComparison.OrdinalIgnoreCase);
        var login = System.Text.Json.JsonSerializer.Deserialize<LoginResponse>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.NotNull(login);
        return (login, cookie);
    }

    private async Task AssertRevokedAsync((LoginResponse Login, string Cookie) session, string cookie, byte reason)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(session.Login.AccessToken);
        var sessionId = Guid.Parse(jwt.Claims.Single(c => c.Type == "sid").Value);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var stored = await db.AuthSessions.SingleAsync(s => s.Id == sessionId && s.UserId == session.Login.UserId);
            Assert.NotNull(stored.RevokedAtUtc);
            Assert.Equal(reason, stored.RevocationReason);
        }
        await AssertAccessAsync(session.Login.AccessToken, HttpStatusCode.Unauthorized);
        using var refresh = await RefreshAsync(cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    private async Task AssertAccessAsync(string token, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/buyer/profile");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
    }

    private async Task<HttpResponseMessage> RefreshAsync(string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        Trusted(request);
        request.Headers.Add("Cookie", cookie);
        return await fixture.Client.SendAsync(request);
    }

    private static string ExtractCookie(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Set-Cookie"), h => h.StartsWith("__Host-refresh=", StringComparison.Ordinal)).Split(';', 2)[0];

    private static void Trusted(HttpRequestMessage request)
    {
        request.Headers.Add("Origin", Origin);
        request.Headers.Add("X-CSRF-Protection", "1");
    }
}
