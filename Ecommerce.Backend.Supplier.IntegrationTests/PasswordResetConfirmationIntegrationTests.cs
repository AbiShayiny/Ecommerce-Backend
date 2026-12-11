using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class PasswordResetConfirmationIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string NewPassword = "NewExamplePassword-2026!";

    [Theory]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(15, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public async Task ResetConfirmationEnforcesPasswordBoundaries(int length, bool accepted)
    {
        var account = await CreateBuyerAsync();
        var token = await GenerateResetTokenAsync(account.UserId);
        var password = new string('x', length);
        using var response = await ConfirmAsync(account.Email, token, password, password);
        Assert.Equal(accepted ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(account.UserId.ToString("D"));
        Assert.NotNull(user);
        Assert.True(await users.CheckPasswordAsync(user, accepted ? password : "OriginalBuyerPassword-2026!"));
    }

    [Fact]
    public async Task BuyerPasswordLoginSessionIsRevokedByPasswordReset()
    {
        const string oldPassword = "OriginalBuyerPassword-2026!";
        var buyer = await CreateBuyerAsync(oldPassword);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email = buyer.Email, password = oldPassword }) };
        request.Headers.Add("Origin", "https://integration.test");
        request.Headers.Add("X-CSRF-Protection", "1");
        using var login = await fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(body);
        Assert.Equal(buyer.UserId, body.UserId);
        Assert.Equal(UserRoles.Buyer, body.Role);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.Contains("__Host-refresh=", cookie);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        var credential = cookie.Split(';')[0].Split('=')[1];
        using (var profile = new HttpRequestMessage(HttpMethod.Get, "/api/buyer/profile"))
        {
            profile.Headers.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
            using var response = await fixture.Client.SendAsync(profile);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using (var admin = await GetAdminUserAsync(buyer.UserId, body.AccessToken))
            Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
        var token = await GenerateResetTokenAsync(buyer.UserId);
        using var reset = await ConfirmAsync(buyer.Email, token, NewPassword, NewPassword);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        using var refresh = await RefreshAsync(credential);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(buyer.Email, oldPassword));
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(buyer.Email, NewPassword));
    }

    [Fact]
    public async Task BuyerLoginRejectsMissingProfileAndGoogleOnlyAccount()
    {
        var missing = await fixture.CreateUserAsync(UserRoles.Buyer, password: "OriginalBuyerPassword-2026!");
        var google = await CreateGoogleOnlyBuyerAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(missing.Email, "OriginalBuyerPassword-2026!"));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(google.Email, "ArbitraryPassword-2026!"));
    }

    [Fact]
    public async Task Api01TokenResetsAdminPasswordAndRevokesPriorCredentials()
    {
        var oldPassword = "OldExamplePassword-2026!";
        var account = await fixture.CreateUserAsync(UserRoles.Admin, password: oldPassword);
        var credentials = await CreateSessionAsync(account.UserId, UserRoles.Admin);
        var oldAccessToken = credentials.AccessToken;

        fixture.PasswordResetEmailSender.Clear();
        using (var requestResponse = await fixture.Client.PostAsJsonAsync(
                   "/api/auth/password-reset", new { email = account.Email }))
        {
            Assert.Equal(HttpStatusCode.OK, requestResponse.StatusCode);
        }

        var resetEmail = Assert.Single(fixture.PasswordResetEmailSender.Messages);
        var resetUri = new Uri(resetEmail.TextBody.Split("\n\n", StringSplitOptions.None).Last());
        var query = QueryHelpers.ParseQuery(resetUri.Query);
        Assert.Equal(account.Email, query["email"].ToString());
        var token = query["token"].ToString();
        Assert.False(string.IsNullOrWhiteSpace(token));

        using (var previousAccess = await GetAdminUserAsync(account.UserId, oldAccessToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, previousAccess.StatusCode);
        }

        using var confirmation = await ConfirmAsync(account.Email, token, NewPassword, NewPassword);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        var body = await confirmation.Content.ReadAsStringAsync();
        Assert.Contains(PasswordResetConfirmResponse.SuccessMessage, body, StringComparison.Ordinal);
        Assert.DoesNotContain(token, body, StringComparison.Ordinal);
        Assert.DoesNotContain(NewPassword, body, StringComparison.Ordinal);
        Assert.DoesNotContain("refreshCredential", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("accessToken", body, StringComparison.OrdinalIgnoreCase);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var db = services.GetRequiredService<ApplicationDbContext>();
            var user = await userManager.FindByIdAsync(account.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True(await userManager.CheckPasswordAsync(user, NewPassword));
            Assert.False(await userManager.CheckPasswordAsync(user, oldPassword));
            Assert.Equal(credentials.TokenVersion + 1, user.TokenVersion);
            Assert.NotEqual(credentials.SecurityStamp, user.SecurityStamp);
            Assert.True(user.IsActive);
            Assert.Equal(new[] { UserRoles.Admin }, await userManager.GetRolesAsync(user));
            var oldSession = await db.AuthSessions.SingleAsync(session => session.Id == credentials.SessionId);
            Assert.NotNull(oldSession.RevokedAtUtc);
        }

        using (var oldAccess = await GetAdminUserAsync(account.UserId, oldAccessToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldAccess.StatusCode);
        }

        using (var oldRefresh = await RefreshAsync(credentials.RefreshCredential))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldRefresh.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(account.Email, oldPassword));
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(account.Email, NewPassword));

        using var reuse = await ConfirmAsync(account.Email, token, "AnotherNewPassword-2026!", "AnotherNewPassword-2026!");
        AssertInvalidReset(reuse);
    }

    [Fact]
    public async Task EligibleBuyerAndApprovedSupplierCanResetWithoutChangingTheirRolesOrApproval()
    {
        var buyer = await CreateBuyerAsync();
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var buyerToken = await GenerateResetTokenAsync(buyer.UserId);
        var supplierToken = await GenerateResetTokenAsync(supplier.UserId);

        using (var buyerReset = await ConfirmAsync(buyer.Email, buyerToken, NewPassword, NewPassword))
        {
            Assert.Equal(HttpStatusCode.OK, buyerReset.StatusCode);
        }

        using (var supplierReset = await ConfirmAsync(supplier.Email, supplierToken, NewPassword, NewPassword))
        {
            Assert.Equal(HttpStatusCode.OK, supplierReset.StatusCode);
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var db = services.GetRequiredService<ApplicationDbContext>();
        foreach (var account in new[] { buyer, (supplier.UserId, supplier.Email) })
        {
            var user = await userManager.FindByIdAsync(account.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True(await userManager.CheckPasswordAsync(user, NewPassword));
            Assert.Equal(new[] { account.UserId == buyer.UserId ? UserRoles.Buyer : UserRoles.Supplier },
                await userManager.GetRolesAsync(user));
        }

        Assert.Equal(SupplierApprovalStatus.Approved,
            (await db.Suppliers.SingleAsync(item => item.ApplicationUserId == supplier.UserId)).ApprovalStatus);
    }

    [Fact]
    public async Task InvalidExpiredMalformedAndIneligibleResetRequestsUseOneGenericResponse()
    {
        var first = await CreateBuyerAsync();
        var second = await CreateBuyerAsync();
        var validToken = await GenerateResetTokenAsync(first.UserId);
        var expiredToken = await GenerateExpiredResetTokenAsync(first.UserId);
        var inactive = await fixture.CreateUserAsync(UserRoles.Admin, isActive: false);
        var inactiveToken = await GenerateResetTokenAsync(inactive.UserId);
        var googleOnly = await CreateGoogleOnlyBuyerAsync();
        var googleOnlyToken = await GenerateResetTokenAsync(googleOnly.UserId);
        var pending = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var pendingToken = await GenerateResetTokenAsync(pending.UserId);
        var rejected = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Rejected, rejectionReason: "Synthetic reason.");
        var rejectedToken = await GenerateResetTokenAsync(rejected.UserId);

        var attempts = new (string Email, string Token)[]
        {
            (first.Email, "definitely-not-a-protected-token"),
            (first.Email, "%%%malformed%%%"),
            (first.Email, expiredToken),
            (second.Email, validToken),
            ($"unknown-{Guid.NewGuid():N}@integration.test", validToken),
            (inactive.Email, inactiveToken),
            (googleOnly.Email, googleOnlyToken),
            (pending.Email, pendingToken),
            (rejected.Email, rejectedToken)
        };

        var errorTitles = new List<string?>();
        foreach (var attempt in attempts)
        {
            using var response = await ConfirmAsync(attempt.Email, attempt.Token, NewPassword, NewPassword);
            AssertInvalidReset(response);
            using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            errorTitles.Add(body.RootElement.GetProperty("title").GetString());
        }

        Assert.All(errorTitles, title => Assert.Equal("The password reset link is invalid or expired.", title));
        Assert.All(errorTitles, title => Assert.Equal(errorTitles[0], title));

        using (var mismatch = await ConfirmAsync(first.Email, validToken, NewPassword, "OtherNewPassword-2026!"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        }

        using (var weakPassword = await ConfirmAsync(first.Email, validToken, "short", "short"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, weakPassword.StatusCode);
            var body = await weakPassword.Content.ReadAsStringAsync();
            Assert.Contains("New password must be at least 8 characters", body, StringComparison.Ordinal);
        }

        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var db = services.GetRequiredService<ApplicationDbContext>();
        var googleUser = await userManager.FindByIdAsync(googleOnly.UserId.ToString("D"));
        Assert.NotNull(googleUser);
        Assert.Null(googleUser.PasswordHash);
        Assert.Equal(SupplierApprovalStatus.Pending,
            (await db.Suppliers.SingleAsync(item => item.ApplicationUserId == pending.UserId)).ApprovalStatus);
        Assert.Equal(SupplierApprovalStatus.Rejected,
            (await db.Suppliers.SingleAsync(item => item.ApplicationUserId == rejected.UserId)).ApprovalStatus);
    }

    [Fact]
    public async Task ConcurrentConfirmationAllowsOnlyOneUseOfTheToken()
    {
        var buyer = await CreateBuyerAsync();
        var token = await GenerateResetTokenAsync(buyer.UserId);

        var attempts = await Task.WhenAll(
            ConfirmAsync(buyer.Email, token, NewPassword, NewPassword),
            ConfirmAsync(buyer.Email, token, NewPassword, NewPassword));
        try
        {
            Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.BadRequest);
            var invalidBody = await attempts.Single(response => response.StatusCode == HttpStatusCode.BadRequest)
                .Content.ReadAsStringAsync();
            Assert.Contains("The password reset link is invalid or expired.", invalidBody, StringComparison.Ordinal);
        }
        finally
        {
            foreach (var response in attempts)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task SessionRevocationFailureRollsBackPasswordStampAndTokenVersion()
    {
        var oldPassword = "RollbackOriginalPassword-2026!";
        var buyer = await CreateBuyerAsync(oldPassword);
        var credentials = await CreateSessionAsync(buyer.UserId, UserRoles.Buyer);
        var token = await GenerateResetTokenAsync(buyer.UserId);
        var capturedLogs = new CapturingLoggerProvider();
        fixture.Services.GetRequiredService<ILoggerFactory>().AddProvider(capturedLogs);
        fixture.CommandInterceptor.FailBeforePasswordResetSessionRevocation();

        using (var failedReset = await ConfirmAsync(buyer.Email, token, NewPassword, NewPassword))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, failedReset.StatusCode);
            var body = await failedReset.Content.ReadAsStringAsync();
            Assert.DoesNotContain(token, body, StringComparison.Ordinal);
            Assert.DoesNotContain(NewPassword, body, StringComparison.Ordinal);
        }

        Assert.Contains(capturedLogs.Entries, message =>
            message.Contains("Password reset confirmation failed unexpectedly.", StringComparison.Ordinal));
        Assert.DoesNotContain(capturedLogs.Entries, message => message.Contains(token, StringComparison.Ordinal));
        Assert.DoesNotContain(capturedLogs.Entries, message => message.Contains(NewPassword, StringComparison.Ordinal));

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var db = services.GetRequiredService<ApplicationDbContext>();
            var user = await userManager.FindByIdAsync(buyer.UserId.ToString("D"));
            Assert.NotNull(user);
            Assert.True(await userManager.CheckPasswordAsync(user, oldPassword));
            Assert.False(await userManager.CheckPasswordAsync(user, NewPassword));
            Assert.Equal(credentials.TokenVersion, user.TokenVersion);
            Assert.Equal(credentials.SecurityStamp, user.SecurityStamp);
            Assert.Null((await db.AuthSessions.SingleAsync(session => session.Id == credentials.SessionId)).RevokedAtUtc);
            Assert.True(await userManager.VerifyUserTokenAsync(
                user,
                PasswordResetDataProtectorTokenProvider.ProviderName,
                UserManager<ApplicationUser>.ResetPasswordTokenPurpose,
                token));
        }

        using var retry = await ConfirmAsync(buyer.Email, token, NewPassword, NewPassword);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task ConcurrentRefreshCannotRestoreCredentialsAcrossPasswordResetOrReactivation()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var credentials = await CreateSessionAsync(supplier.UserId, UserRoles.Supplier);
        var token = await GenerateResetTokenAsync(supplier.UserId);

        var resetTask = ConfirmAsync(supplier.Email, token, NewPassword, NewPassword);
        var refreshTask = RefreshAsync(credentials.RefreshCredential);
        await Task.WhenAll(resetTask, refreshTask);
        using var reset = await resetTask;
        using var refresh = await refreshTask;

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Contains(refresh.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized });
        var rotatedCookie = refresh.StatusCode == HttpStatusCode.OK
            ? refresh.Headers.GetValues("Set-Cookie").Single().Split(';', 2)[0]
            : null;

        using (var oldRefresh = await RefreshAsync(credentials.RefreshCredential))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldRefresh.StatusCode);
        }

        if (rotatedCookie is not null)
        {
            using var rotatedRefresh = await RefreshAsync(rotatedCookie[(rotatedCookie.IndexOf('=') + 1)..]);
            Assert.Equal(HttpStatusCode.Unauthorized, rotatedRefresh.StatusCode);
        }

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var adminStatus = services.GetRequiredService<IAdminAccountStatusService>();
            var db = services.GetRequiredService<ApplicationDbContext>();
            var admin = await db.Users.SingleAsync(user => user.Id == fixture.AdminUserId);
            Assert.Equal(AdminAccountStatusResult.Succeeded, await adminStatus.SetStatusAsync(
                fixture.AdminUserId, admin.TokenVersion, supplier.UserId, false, "synthetic", CancellationToken.None));
            Assert.Equal(AdminAccountStatusResult.Succeeded, await adminStatus.SetStatusAsync(
                fixture.AdminUserId, admin.TokenVersion, supplier.UserId, true, null, CancellationToken.None));
        }

        using var afterReactivation = await RefreshAsync(
            rotatedCookie is null ? credentials.RefreshCredential : rotatedCookie[(rotatedCookie.IndexOf('=') + 1)..]);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReactivation.StatusCode);
    }

    private async Task<(Guid UserId, string Email)> CreateBuyerAsync(
        string password = "OriginalBuyerPassword-2026!")
    {
        var account = await fixture.CreateUserAsync(UserRoles.Buyer, password: password);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Buyers.Add(new Buyer { ApplicationUserId = account.UserId, FullName = "Synthetic Reset Buyer" });
        await db.SaveChangesAsync();
        return account;
    }

    private async Task<(Guid UserId, string Email)> CreateGoogleOnlyBuyerAsync()
    {
        var account = await fixture.CreateUserAsync(UserRoles.Buyer);
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(account.UserId.ToString("D"));
        Assert.NotNull(user);
        Assert.True((await userManager.RemovePasswordAsync(user)).Succeeded);
        Assert.True((await userManager.AddLoginAsync(
            user, new UserLoginInfo("Google", $"synthetic-{user.Id:N}", "Google"))).Succeeded);
        db.Buyers.Add(new Buyer { ApplicationUserId = account.UserId, FullName = "Synthetic Google Buyer" });
        await db.SaveChangesAsync();
        return account;
    }

    private async Task<string> GenerateResetTokenAsync(Guid userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString("D"));
        Assert.NotNull(user);
        return await userManager.GeneratePasswordResetTokenAsync(user);
    }

    private async Task<string> GenerateExpiredResetTokenAsync(Guid userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var dataProtection = services.GetRequiredService<IDataProtectionProvider>();
        var user = await userManager.FindByIdAsync(userId.ToString("D"));
        Assert.NotNull(user);

        using var payload = new MemoryStream();
        using (var writer = new BinaryWriter(payload, new UTF8Encoding(false, true), leaveOpen: true))
        {
            writer.Write(DateTimeOffset.UtcNow.AddMinutes(-31).UtcTicks);
            writer.Write(await userManager.GetUserIdAsync(user));
            writer.Write(UserManager<ApplicationUser>.ResetPasswordTokenPurpose);
            writer.Write(await userManager.GetSecurityStampAsync(user) ?? string.Empty);
        }

        var protector = dataProtection.CreateProtector(PasswordResetDataProtectorTokenProvider.ProviderName);
        return Convert.ToBase64String(protector.Protect(payload.ToArray()));
    }

    private async Task<TestSessionCredentials> CreateSessionAsync(Guid userId, string role)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var sessions = services.GetRequiredService<IAuthSessionService>();
        var jwt = services.GetRequiredService<IJwtTokenService>();
        var user = await userManager.FindByIdAsync(userId.ToString("D"));
        Assert.NotNull(user);
        var credentials = await sessions.CreateSessionAsync(userId, role, user.SecurityStamp!, CancellationToken.None);
        Assert.NotNull(credentials);
        var accessToken = jwt.IssueAccessToken(
            credentials.UserId, credentials.Role, credentials.SessionId, credentials.TokenVersion).AccessToken;
        return new TestSessionCredentials(
            credentials.SessionId,
            credentials.RefreshCredential,
            credentials.TokenVersion,
            user.SecurityStamp!,
            accessToken);
    }

    private async Task<HttpResponseMessage> ConfirmAsync(
        string email, string token, string newPassword, string confirmPassword) =>
        await fixture.Client.PostAsJsonAsync("/api/auth/password-reset/confirm", new
        {
            email,
            token,
            newPassword,
            confirmPassword
        });

    private async Task<HttpResponseMessage> RefreshAsync(string credential)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Origin", "https://integration.test");
        request.Headers.Add("X-CSRF-Protection", "1");
        request.Headers.Add("Cookie", $"__Host-refresh={credential}");
        return await fixture.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> GetAdminUserAsync(Guid userId, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/admin/users/{userId:D}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await fixture.Client.SendAsync(request);
    }

    private async Task<HttpStatusCode> LoginStatusAsync(string email, string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest { Email = email, Password = password })
        };
        request.Headers.Add("Origin", "https://integration.test");
        request.Headers.Add("X-CSRF-Protection", "1");
        using var response = await fixture.Client.SendAsync(request);
        return response.StatusCode;
    }

    private static void AssertInvalidReset(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private sealed record TestSessionCredentials(
        Guid SessionId,
        string RefreshCredential,
        long TokenVersion,
        string SecurityStamp,
        string AccessToken);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _entries = new();

        internal string[] Entries => _entries.ToArray();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string categoryName, ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue($"{categoryName}: {formatter(state, exception)}");
            }
        }

        private sealed class NullScope : IDisposable
        {
            internal static NullScope Instance { get; } = new();

            public void Dispose()
            {
            }
        }
    }
}
