using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Constants;
using System.Security.Cryptography;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class GoogleChallengeIntegrationTests(SupplierIntegrationFixture fixture) : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task SyntheticGoogleRejectsInactiveLinkedAccountAndExistingEmailCollision()
    {
        var account = await fixture.CreateUserAsync(UserRoles.Buyer, isActive: false);
        var subject = $"subject-{Guid.NewGuid():N}";
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(account.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True((await users.AddLoginAsync(user, new UserLoginInfo("Google", subject, "Google"))).Succeeded);
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Buyers.Add(new Ecommerce_Backend.Domain.Entities.Buyer.Buyer { ApplicationUserId = account.UserId, FullName = "Synthetic Buyer" });
            await db.SaveChangesAsync();
        }
        var challenge = await CreateChallengeAsync();
        using var inactive = await SignInAsync($"synthetic-google|{subject}|{account.Email}|{challenge.Nonce}|Synthetic Buyer", challenge.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, inactive.StatusCode);
        var collisionChallenge = await CreateChallengeAsync();
        using var collision = await SignInAsync($"synthetic-google|subject-{Guid.NewGuid():N}|{account.Email}|{collisionChallenge.Nonce}|Synthetic Buyer", collisionChallenge.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, collision.StatusCode);
    }
    [Fact]
    public async Task MockedSignInRejectsInvalidAndMismatchedChallengesAndCreatesIsolatedSessions()
    {
        await fixture.CreateUserAsync(Ecommerce_Backend.Domain.Constants.UserRoles.Buyer);
        var mismatchedChallenge = await CreateChallengeAsync();
        var validChallenge = await CreateChallengeAsync();
        var validCredential = SyntheticCredential(validChallenge.Nonce);

        using (var mismatched = await SignInAsync(validCredential, mismatchedChallenge.Cookie))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, mismatched.StatusCode);
        }

        using (var invalid = await SignInAsync("not-a-synthetic-google-credential", validChallenge.Cookie))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        }

        using var successful = await SignInAsync(validCredential, validChallenge.Cookie);
        Assert.Equal(HttpStatusCode.OK, successful.StatusCode);
        var first = await successful.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(first);
        Assert.Equal("Buyer", first.Role);

        using var replay = await SignInAsync(validCredential, validChallenge.Cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        var secondChallenge = await CreateChallengeAsync();
        using var secondResponse = await SignInAsync(
            SyntheticCredential(secondChallenge.Nonce), secondChallenge.Cookie);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        var second = await secondResponse.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(second);
        Assert.NotEqual(first.UserId, second.UserId);
        var handler = new JwtSecurityTokenHandler();
        var firstJwt = handler.ReadJwtToken(first.AccessToken);
        var secondJwt = handler.ReadJwtToken(second.AccessToken);
        Assert.NotEqual(firstJwt.Claims.Single(c => c.Type == "sid").Value,
            secondJwt.Claims.Single(c => c.Type == "sid").Value);
        foreach (var token in new[] { first.AccessToken, second.AccessToken })
        {
            using var profileRequest = new HttpRequestMessage(HttpMethod.Get, "/api/buyer/profile");
            profileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var profile = await fixture.Client.SendAsync(profileRequest);
            Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        }
    }

    [Fact]
    public async Task BrowserBindingExpiryAndSingleUseAreEnforcedWithoutGoogleProvider()
    {
        await using var scope=fixture.Services.CreateAsyncScope();
        var service=scope.ServiceProvider.GetRequiredService<IGoogleChallengeService>();
        var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var first=await service.CreateAsync();
        var other=await service.CreateAsync();
        Assert.False(await service.TryConsumeAsync(first.Nonce,other.BrowserBindingValue));
        Assert.False(await service.TryConsumeAsync("invalid",first.BrowserBindingValue));
        Assert.True(await service.TryConsumeAsync(first.Nonce,first.BrowserBindingValue));
        Assert.False(await service.TryConsumeAsync(first.Nonce,first.BrowserBindingValue));
        var hash=SHA256.HashData(WebEncoders.Base64UrlDecode(other.Nonce));
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.GoogleSignInChallenges SET ExpiresAtUtc = DATEADD(second,-1,SYSUTCDATETIME()) WHERE NonceHash = {hash}");
        Assert.False(await service.TryConsumeAsync(other.Nonce,other.BrowserBindingValue));
    }

    private async Task<(string Nonce, string Cookie)> CreateChallengeAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/google/challenge")
        {
            Content = JsonContent.Create(new { })
        };
        request.Headers.Add("Origin", fixture.FrontendOrigin);
        request.Headers.Add("X-CSRF-Protection", "1");
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var challenge = await response.Content.ReadFromJsonAsync<GoogleChallengeResponse>();
        Assert.NotNull(challenge);
        Assert.True(challenge.ExpiresAtUtc > DateTimeOffset.UtcNow);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"))
            .Split(';', 2)[0];
        Assert.StartsWith("__Host-google-challenge=", cookie, StringComparison.Ordinal);
        return (challenge.Nonce, cookie);
    }

    private Task<HttpResponseMessage> SignInAsync(string credential, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/google/sign-in")
        {
            Content = JsonContent.Create(new { credential })
        };
        request.Headers.Add("Origin", fixture.FrontendOrigin);
        request.Headers.Add("X-CSRF-Protection", "1");
        request.Headers.Add("Cookie", cookie);
        return fixture.Client.SendAsync(request);
    }

    private static string SyntheticCredential(string nonce) =>
        $"synthetic-google|subject-{Guid.NewGuid():N}|google-{Guid.NewGuid():N}@integration.test|{nonce}|Synthetic Buyer";
}
