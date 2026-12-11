using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class AdminProfileIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task ActiveAdminGetsOwnProfileWithNoStoreAndNoSecurityFieldsOrWrites()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var before = await ReadAccountSnapshotAsync(admin.UserId);

        using var response = await GetProfileAsync(token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("PasswordHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecurityStamp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ConcurrencyStamp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TokenVersion", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Session", json, StringComparison.OrdinalIgnoreCase);

        var profile = await response.Content.ReadFromJsonAsync<AdminProfileResponse>();
        Assert.NotNull(profile);
        Assert.Equal(admin.UserId, profile.UserId);
        Assert.Equal(admin.Email, profile.Email);
        Assert.Equal("0770000000", profile.PhoneNumber);
        Assert.Equal(UserRoles.Admin, profile.Role);
        Assert.True(profile.IsActive);
        Assert.Equal(before, await ReadAccountSnapshotAsync(admin.UserId));
    }

    [Fact]
    public async Task SeparateAdminTokensReturnOnlyTheirOwnProfileEvenIfAnotherIdIsSentAsQuery()
    {
        var first = await fixture.CreateUserAsync(UserRoles.Admin);
        var second = await fixture.CreateUserAsync(UserRoles.Admin);

        using var firstResponse = await GetProfileAsync(
            fixture.IssueToken(first.UserId, UserRoles.Admin), $"?userId={second.UserId:D}");
        using var secondResponse = await GetProfileAsync(
            fixture.IssueToken(second.UserId, UserRoles.Admin), $"?userId={first.UserId:D}");

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        var firstProfile = await firstResponse.Content.ReadFromJsonAsync<AdminProfileResponse>();
        var secondProfile = await secondResponse.Content.ReadFromJsonAsync<AdminProfileResponse>();
        Assert.Equal(first.UserId, firstProfile?.UserId);
        Assert.Equal(first.Email, firstProfile?.Email);
        Assert.Equal(second.UserId, secondProfile?.UserId);
        Assert.Equal(second.Email, secondProfile?.Email);
        Assert.NotEqual(firstProfile?.UserId, secondProfile?.UserId);
    }

    [Fact]
    public async Task AnonymousRequestIsDenied()
    {
        using var response = await GetProfileAsync(token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(UserRoles.Buyer)]
    [InlineData(UserRoles.Supplier)]
    public async Task NonAdminRoleCannotReadAdminProfile(string role)
    {
        Guid userId;
        if (role == UserRoles.Supplier)
        {
            userId = (await fixture.CreateSupplierAsync(
                Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Approved)).UserId;
        }
        else
        {
            userId = (await fixture.CreateUserAsync(role)).UserId;
        }

        using var response = await GetProfileAsync(fixture.IssueToken(userId, role));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task InvalidAndExpiredJwtTokensAreDenied()
    {
        using (var invalid = await GetProfileAsync("not-a-valid-jwt"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        }

        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        using var expired = await GetProfileAsync(IssueExpiredToken(admin.UserId));

        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task RevokedAuthenticationSessionIsDenied()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var sessionId = Guid.Parse(new JwtSecurityTokenHandler()
            .ReadJwtToken(token).Claims.Single(claim => claim.Type == JwtOptions.SessionClaimType).Value);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var session = await db.AuthSessions.SingleAsync(candidate => candidate.Id == sessionId);
            session.RevokedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        using var response = await GetProfileAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MissingAccountFailsClosedInTheProfileService()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IAdminProfileReadService>();
        var result = await service.GetOwnProfileAsync(
            new AuthenticatedJwtAccount(Guid.NewGuid(), 0), CancellationToken.None);

        Assert.Equal(AdminProfileReadOutcome.Unauthenticated, result.Outcome);
        Assert.Null(result.Profile);
    }

    [Fact]
    public async Task InactiveAccountIsDeniedByCurrentJwtAccountValidation()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        await SetActiveAsync(admin.UserId, false);

        using var response = await GetProfileAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RemovedAdminRoleFailsClosedAtAuthenticationAndProfileServiceLayers()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(admin.UserId.ToString("D"));
            Assert.NotNull(user);
            var removal = await userManager.RemoveFromRoleAsync(user!, UserRoles.Admin);
            Assert.True(removal.Succeeded);

            var profileService = scope.ServiceProvider.GetRequiredService<IAdminProfileReadService>();
            var profile = await profileService.GetOwnProfileAsync(
                new AuthenticatedJwtAccount(admin.UserId, user!.TokenVersion), CancellationToken.None);
            Assert.Equal(AdminProfileReadOutcome.AccessDenied, profile.Outcome);
            Assert.Null(profile.Profile);
        }

        using var response = await GetProfileAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task NullableProfileFieldsRemainNullInTheResponse()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(candidate => candidate.Id == admin.UserId);
            user.Email = null;
            user.PhoneNumber = null;
            await db.SaveChangesAsync();
        }

        using var response = await GetProfileAsync(fixture.IssueToken(admin.UserId, UserRoles.Admin));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<AdminProfileResponse>();
        Assert.NotNull(json);
        Assert.Null(json.Email);
        Assert.Null(json.PhoneNumber);
    }

    private async Task<HttpResponseMessage> GetProfileAsync(string? token, string query = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/profile" + query);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task<AccountSnapshot> ReadAccountSnapshotAsync(Guid userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new AccountSnapshot(
                user.Id,
                user.Email,
                user.PhoneNumber,
                user.IsActive,
                user.TokenVersion,
                user.SecurityStamp,
                user.ConcurrencyStamp))
            .SingleAsync();
    }

    private async Task SetActiveAsync(Guid userId, bool isActive)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.IsActive = isActive;
        await db.SaveChangesAsync();
    }

    private string IssueExpiredToken(Guid userId)
    {
        var bearerOptions = fixture.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        var signingKey = Assert.IsType<SymmetricSecurityKey>(
            bearerOptions.TokenValidationParameters.IssuerSigningKey);
        var credentials = new SigningCredentials(
            signingKey, JwtOptions.Algorithm);
        var issuer = Assert.IsType<string>(bearerOptions.TokenValidationParameters.ValidIssuer);
        var audience = Assert.IsType<string>(bearerOptions.TokenValidationParameters.ValidAudience);
        var issuedAt = DateTime.UtcNow.AddHours(-2);
        var payload = new JwtPayload
        {
            { JwtRegisteredClaimNames.Iss, issuer },
            { JwtRegisteredClaimNames.Aud, audience },
            { JwtOptions.SubjectClaimType, userId.ToString("D") },
            { JwtOptions.RoleClaimType, UserRoles.Admin },
            { JwtOptions.TokenVersionClaimType, 0L },
            { JwtRegisteredClaimNames.Iat, new DateTimeOffset(issuedAt).ToUnixTimeSeconds() },
            { JwtRegisteredClaimNames.Exp, new DateTimeOffset(issuedAt.AddMinutes(1)).ToUnixTimeSeconds() },
            { JwtOptions.SessionClaimType, Guid.NewGuid().ToString("D") }
        };
        return new JwtSecurityTokenHandler().WriteToken(
            new JwtSecurityToken(new JwtHeader(credentials), payload));
    }

    private sealed record AccountSnapshot(
        Guid UserId,
        string? Email,
        string? PhoneNumber,
        bool IsActive,
        long TokenVersion,
        string? SecurityStamp,
        string? ConcurrencyStamp);
}
