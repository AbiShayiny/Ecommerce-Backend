using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class AdminProfileUpdateIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task AdminCanUpdateOwnPhoneAndIdentitySecurityBehaviorIsPreserved()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        await SetPhoneConfirmedAsync(admin.UserId, true);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var before = await ReadAccountSnapshotAsync(admin.UserId);
        string resetToken;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await manager.FindByIdAsync(admin.UserId.ToString("D"));
            Assert.NotNull(user);
            resetToken = await manager.GeneratePasswordResetTokenAsync(user!);
        }

        using var response = await PutPhoneAsync(token, " 0771234567 ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("PasswordHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecurityStamp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ConcurrencyStamp", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TokenVersion", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Session", json, StringComparison.OrdinalIgnoreCase);
        using (var document = JsonDocument.Parse(json))
        {
            var names = document.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
            Assert.Equal(new[] { "userId", "email", "phoneNumber", "role", "isActive" }, names);
        }

        var profile = await response.Content.ReadFromJsonAsync<AdminProfileResponse>();
        Assert.NotNull(profile);
        Assert.Equal(admin.UserId, profile.UserId);
        Assert.Equal(admin.Email, profile.Email);
        Assert.Equal("0771234567", profile.PhoneNumber);
        Assert.Equal(UserRoles.Admin, profile.Role);
        Assert.True(profile.IsActive);

        var after = await ReadAccountSnapshotAsync(admin.UserId);
        Assert.Equal("0771234567", after.PhoneNumber);
        Assert.False(after.PhoneNumberConfirmed);
        Assert.NotEqual(before.SecurityStamp, after.SecurityStamp);
        Assert.NotEqual(before.ConcurrencyStamp, after.ConcurrencyStamp);
        Assert.Equal(before with
        {
            PhoneNumber = "0771234567",
            PhoneNumberConfirmed = false,
            SecurityStamp = after.SecurityStamp,
            ConcurrencyStamp = after.ConcurrencyStamp
        }, after);

        using (var existingSession = await GetProfileAsync(token))
        {
            Assert.Equal(HttpStatusCode.OK, existingSession.StatusCode);
        }

        using var resetResponse = await fixture.Client.PostAsJsonAsync(
            "/api/auth/password-reset/confirm",
            new PasswordResetConfirmRequest
            {
                Email = admin.Email,
                Token = resetToken,
                NewPassword = "ReplacementIntegrationPassword-2026!",
                ConfirmPassword = "ReplacementIntegrationPassword-2026!"
            });
        Assert.Equal(HttpStatusCode.BadRequest, resetResponse.StatusCode);
        Assert.Equal(after, await ReadAccountSnapshotAsync(admin.UserId));
    }

    [Fact]
    public async Task ExplicitNullClearsPhoneNumberAndResetsPhoneConfirmation()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        await SetPhoneConfirmedAsync(admin.UserId, true);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var before = await ReadAccountSnapshotAsync(admin.UserId);

        using var response = await PutPhoneAsync(token, null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<AdminProfileResponse>();
        Assert.NotNull(profile);
        Assert.Null(profile.PhoneNumber);
        var after = await ReadAccountSnapshotAsync(admin.UserId);
        Assert.Null(after.PhoneNumber);
        Assert.False(after.PhoneNumberConfirmed);
        Assert.NotEqual(before.SecurityStamp, after.SecurityStamp);
        Assert.Equal(before with
        {
            PhoneNumber = null,
            PhoneNumberConfirmed = false,
            SecurityStamp = after.SecurityStamp,
            ConcurrencyStamp = after.ConcurrencyStamp
        }, after);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"phoneNumber\":\"\"}")]
    [InlineData("{\"phoneNumber\":\"   \"}")]
    [InlineData("{\"phoneNumber\":\"not-a-phone\"}")]
    [InlineData("{\"phoneNumber\":\"123456789012345678901234567890123\"}")]
    [InlineData("{\"phoneNumber\":\"0771234567\",\"unexpected\":true}")]
    [InlineData("{\"phoneNumber\":\"0771234567\",\"userId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"phoneNumber\":\"0771234567\",\"email\":\"attacker@example.test\"}")]
    [InlineData("{\"phoneNumber\":\"0771234567\",\"role\":\"Buyer\"}")]
    [InlineData("{\"phoneNumber\":\"0771234567\",\"isActive\":false}")]
    [InlineData("{\"phoneNumber\":\"0771234567\",\"passwordHash\":\"modified\"}")]
    [InlineData("{\"phoneNumber\":\"0771234567\",\"tokenVersion\":999}")]
    public async Task InvalidOrProtectedRequestBodiesReturn400WithoutChangingAccount(string body)
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var before = await ReadAccountSnapshotAsync(admin.UserId);

        using var response = await PutRawAsync(token, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, await ReadAccountSnapshotAsync(admin.UserId));
    }

    [Fact]
    public async Task UnsupportedContentTypeReturns415()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);

        using var response = await PutRawAsync(
            fixture.IssueToken(admin.UserId, UserRoles.Admin),
            "{\"phoneNumber\":\"0771234567\"}",
            "text/plain");

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task AnonymousNonAdminInvalidAndExpiredTokensAreDenied()
    {
        using (var anonymous = await PutPhoneAsync(null, "0771234567"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        using (var buyerResponse = await PutPhoneAsync(
            fixture.IssueToken(buyer.UserId, UserRoles.Buyer), "0771234567"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, buyerResponse.StatusCode);
        }

        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        using (var supplierResponse = await PutPhoneAsync(
            fixture.IssueToken(supplier.UserId, UserRoles.Supplier), "0771234567"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, supplierResponse.StatusCode);
        }

        using (var invalid = await PutPhoneAsync("not-a-valid-jwt", "0771234567"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        }

        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        using var expired = await PutPhoneAsync(IssueExpiredToken(admin.UserId), "0771234567");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task RevokedSessionInactiveAccountAndRemovedAdminRoleAreDenied()
    {
        var revokedAdmin = await fixture.CreateUserAsync(UserRoles.Admin);
        var revokedToken = fixture.IssueToken(revokedAdmin.UserId, UserRoles.Admin);
        var revokedSessionId = ReadSessionId(revokedToken);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var session = await db.AuthSessions.SingleAsync(item => item.Id == revokedSessionId);
            session.RevokedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        using (var revoked = await PutPhoneAsync(revokedToken, "0771234567"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        }

        var inactive = await fixture.CreateUserAsync(UserRoles.Admin);
        var inactiveToken = fixture.IssueToken(inactive.UserId, UserRoles.Admin);
        await SetActiveAsync(inactive.UserId, false);
        using (var inactiveResponse = await PutPhoneAsync(inactiveToken, "0771234567"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, inactiveResponse.StatusCode);
        }

        var removed = await fixture.CreateUserAsync(UserRoles.Admin);
        var removedToken = fixture.IssueToken(removed.UserId, UserRoles.Admin);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await manager.FindByIdAsync(removed.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True((await manager.RemoveFromRoleAsync(user!, UserRoles.Admin)).Succeeded);
        }
        using var removedResponse = await PutPhoneAsync(removedToken, "0771234567");
        Assert.Equal(HttpStatusCode.Unauthorized, removedResponse.StatusCode);
    }

    [Fact]
    public async Task MissingAccountFailsClosedInTheUpdateService()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IAdminProfileUpdateService>();

        var result = await service.UpdateOwnProfileAsync(
            new AuthenticatedJwtAccount(Guid.NewGuid(), 0),
            Guid.NewGuid(),
            new UpdateAdminProfileRequest { PhoneNumber = "0771234567" },
            CancellationToken.None);

        Assert.Equal(AdminProfileUpdateOutcome.Unauthenticated, result.Outcome);
        Assert.Null(result.Profile);
    }

    [Fact]
    public async Task TwoAdminsCanUpdateOnlyTheirOwnProfiles()
    {
        var first = await fixture.CreateUserAsync(UserRoles.Admin);
        var second = await fixture.CreateUserAsync(UserRoles.Admin);

        using var firstResponse = await PutPhoneAsync(
            fixture.IssueToken(first.UserId, UserRoles.Admin), "0771111111", $"?userId={second.UserId:D}");
        using var secondResponse = await PutPhoneAsync(
            fixture.IssueToken(second.UserId, UserRoles.Admin), "0772222222", $"?userId={first.UserId:D}");

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.Equal("0771111111", (await ReadAccountSnapshotAsync(first.UserId)).PhoneNumber);
        Assert.Equal("0772222222", (await ReadAccountSnapshotAsync(second.UserId)).PhoneNumber);
    }

    [Fact]
    public async Task UnchangedPhoneReturns200WithoutIdentityWrites()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        await SetPhoneConfirmedAsync(admin.UserId, true);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var before = await ReadAccountSnapshotAsync(admin.UserId);

        using var response = await PutPhoneAsync(token, " 0770000000 ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<AdminProfileResponse>();
        Assert.Equal("0770000000", profile?.PhoneNumber);
        Assert.Equal(before, await ReadAccountSnapshotAsync(admin.UserId));
    }

    [Fact]
    public async Task NestedAvailabilityFailureReturns503WithoutPersistingPhoneOrExposingDetails()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var before = await ReadAccountSnapshotAsync(admin.UserId);
        var interceptor = fixture.AdminProfileConcurrencyInterceptor;
        interceptor.ArmProfileSaveFailure(
            admin.UserId,
            new InvalidOperationException(
                "synthetic execution wrapper",
                new DbUpdateException(
                    "synthetic update wrapper",
                    new TimeoutException("synthetic-database-diagnostic"))));
        try
        {
            using var response = await PutPhoneAsync(token, "0778888888");

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("synthetic-database-diagnostic", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("synthetic execution wrapper", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DbUpdateException", body, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(before, await ReadAccountSnapshotAsync(admin.UserId));
        }
        finally
        {
            interceptor.Disarm();
        }
    }

    [Fact]
    public async Task OverlappingUpdatesReturnOneSuccessAndOneConcurrencyConflict()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var interceptor = fixture.AdminProfileConcurrencyInterceptor;
        interceptor.ArmConcurrentProfileUpdates(admin.UserId);
        try
        {
            var firstTask = PutPhoneAsync(token, "0773333333");
            var secondTask = PutPhoneAsync(token, "0774444444");
            using var first = await firstTask;
            using var second = await secondTask;

            Assert.Equal(2, interceptor.Arrivals);
            Assert.Equal(
                new[] { HttpStatusCode.OK, HttpStatusCode.Conflict },
                new[] { first.StatusCode, second.StatusCode }.OrderBy(status => (int)status).ToArray());
            Assert.Contains((await ReadAccountSnapshotAsync(admin.UserId)).PhoneNumber,
                new[] { "0773333333", "0774444444" });
        }
        finally
        {
            interceptor.Disarm();
        }
    }

    [Fact]
    public async Task ConcurrentDeactivationAndProfileUpdateCannotBothSucceed()
    {
        var admin = await fixture.CreateUserAsync(UserRoles.Admin);
        var token = fixture.IssueToken(admin.UserId, UserRoles.Admin);
        var interceptor = fixture.AdminProfileConcurrencyInterceptor;
        interceptor.ArmProfileVsDeactivation(admin.UserId);
        try
        {
            var profileTask = PutPhoneAsync(token, "0775555555");
            await interceptor.WaitForProfileSaveAsync().WaitAsync(TimeSpan.FromSeconds(20));
            var deactivationTask = TryDeactivateAsync(admin.UserId);

            using var profileResponse = await profileTask;
            var deactivationSucceeded = await deactivationTask;
            Assert.False(profileResponse.StatusCode == HttpStatusCode.OK && deactivationSucceeded);

            if (deactivationSucceeded)
            {
                using var afterDeactivation = await PutPhoneAsync(token, "0776666666");
                Assert.Equal(HttpStatusCode.Unauthorized, afterDeactivation.StatusCode);
            }
        }
        finally
        {
            interceptor.Disarm();
        }
    }

    private async Task<HttpResponseMessage> PutPhoneAsync(string? token, string? phoneNumber, string query = "") =>
        await PutRawAsync(token, JsonSerializer.Serialize(
            new UpdateAdminProfileRequest { PhoneNumber = phoneNumber }, WebJson), "application/json", query);

    private async Task<HttpResponseMessage> PutRawAsync(
        string? token, string body, string contentType = "application/json", string query = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/admin/profile" + query)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await fixture.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> GetProfileAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/profile");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await fixture.Client.SendAsync(request);
    }

    private async Task<AccountSnapshot> ReadAccountSnapshotAsync(Guid userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(candidate => candidate.Id == userId);
        var roles = await (from membership in db.UserRoles
                           join role in db.Roles on membership.RoleId equals role.Id
                           where membership.UserId == userId
                           orderby role.Name
                           select role.Name).ToListAsync();
        var sessions = await db.AuthSessions.AsNoTracking()
            .Where(session => session.UserId == userId)
            .OrderBy(session => session.Id)
            .Select(session => session.Id)
            .ToListAsync();

        return new AccountSnapshot(
            user.Id,
            user.Email,
            user.NormalizedEmail,
            user.UserName,
            user.NormalizedUserName,
            user.PhoneNumber,
            user.IsActive,
            user.TokenVersion,
            user.SecurityStamp,
            user.ConcurrencyStamp,
            user.PasswordHash,
            user.EmailConfirmed,
            user.PhoneNumberConfirmed,
            user.LockoutEnabled,
            user.LockoutEnd,
            user.AccessFailedCount,
            string.Join('|', roles),
            string.Join('|', sessions));
    }

    private async Task SetPhoneConfirmedAsync(Guid userId, bool confirmed)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.PhoneNumberConfirmed = confirmed;
        await db.SaveChangesAsync();
    }

    private async Task SetActiveAsync(Guid userId, bool isActive)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        user.IsActive = isActive;
        await db.SaveChangesAsync();
    }

    private async Task<bool> TryDeactivateAsync(Guid userId)
    {
        try
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
            user.IsActive = false;
            user.TokenVersion++;
            await db.SaveChangesAsync();
            return true;
        }
        catch (Exception exception) when (IsConcurrencyFailure(exception))
        {
            return false;
        }
    }

    private string IssueExpiredToken(Guid userId)
    {
        var options = fixture.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        var signingKey = Assert.IsType<SymmetricSecurityKey>(options.TokenValidationParameters.IssuerSigningKey);
        var credentials = new SigningCredentials(signingKey, JwtOptions.Algorithm);
        var issuer = Assert.IsType<string>(options.TokenValidationParameters.ValidIssuer);
        var audience = Assert.IsType<string>(options.TokenValidationParameters.ValidAudience);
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
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(new JwtHeader(credentials), payload));
    }

    private static Guid ReadSessionId(string token) => Guid.Parse(new JwtSecurityTokenHandler()
        .ReadJwtToken(token).Claims.Single(claim => claim.Type == JwtOptions.SessionClaimType).Value);

    private static bool IsConcurrencyFailure(Exception exception) => exception switch
    {
        DbUpdateConcurrencyException => true,
        Microsoft.Data.SqlClient.SqlException { Number: 1205 } => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(IsConcurrencyFailure),
        _ when exception.InnerException is { } inner => IsConcurrencyFailure(inner),
        _ => false
    };

    private sealed record AccountSnapshot(
        Guid UserId,
        string? Email,
        string? NormalizedEmail,
        string? UserName,
        string? NormalizedUserName,
        string? PhoneNumber,
        bool IsActive,
        long TokenVersion,
        string? SecurityStamp,
        string? ConcurrencyStamp,
        string? PasswordHash,
        bool EmailConfirmed,
        bool PhoneNumberConfirmed,
        bool LockoutEnabled,
        DateTimeOffset? LockoutEnd,
        int AccessFailedCount,
        string Roles,
        string Sessions);
}
