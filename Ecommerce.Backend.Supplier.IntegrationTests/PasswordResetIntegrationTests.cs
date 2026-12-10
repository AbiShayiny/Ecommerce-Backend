using System.Net;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Email;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class PasswordResetIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task PasswordResetRequestHandlesEligibilityDeliverySecurityAndAbuseControls()
    {
        fixture.PasswordResetEmailSender.Clear();
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var pendingSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var rejectedSupplier = await fixture.CreateSupplierAsync(
            SupplierApprovalStatus.Rejected, rejectionReason: "Synthetic rejection reason.");
        var inactive = await fixture.CreateUserAsync(UserRoles.Buyer, isActive: false);
        var googleOnly = await CreateGoogleOnlyUserAsync();
        var deliveryFailure = await fixture.CreateUserAsync(UserRoles.Buyer);

        var initialState = await ReadBuyerStateAsync(buyer.UserId);

        var buyerResponse = await RequestAsync(buyer.Email);
        AssertGenericSuccess(buyerResponse);
        var buyerEmail = Assert.Single(fixture.PasswordResetEmailSender.Messages);
        Assert.Equal(buyer.Email, buyerEmail.ToAddress);
        Assert.Contains("https://integration.test/reset-password", buyerEmail.TextBody, StringComparison.Ordinal);

        var resetLink = buyerEmail.TextBody.Split("\n\n", StringSplitOptions.None).Last();
        var resetUri = new Uri(resetLink);
        Assert.Equal("https://integration.test/reset-password", resetUri.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(resetUri.Query);
        Assert.Equal(buyer.Email, query["email"].ToString());
        var resetToken = query["token"].ToString();
        Assert.False(string.IsNullOrWhiteSpace(resetToken));
        Assert.DoesNotContain(resetToken, buyerResponse.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(Uri.EscapeDataString(resetToken), buyerResponse.Body, StringComparison.Ordinal);

        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
            var resetUser = await userManager.FindByIdAsync(buyer.UserId.ToString("D"));
            Assert.NotNull(resetUser);
            Assert.True(await userManager.VerifyUserTokenAsync(
                resetUser,
                PasswordResetDataProtectorTokenProvider.ProviderName,
                UserManager<ApplicationUser>.ResetPasswordTokenPurpose,
                resetToken));
            Assert.Equal("EcommercePasswordReset",
                services.GetRequiredService<IOptions<IdentityOptions>>().Value.Tokens.PasswordResetTokenProvider);
            Assert.Equal(TimeSpan.FromMinutes(30),
                services.GetRequiredService<IOptions<PasswordResetTokenProviderOptions>>().Value.TokenLifespan);
            Assert.NotEqual(TimeSpan.FromMinutes(30),
                services.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value.TokenLifespan);
        }

        AssertGenericSuccess(await RequestAsync(buyer.Email));
        Assert.Single(fixture.PasswordResetEmailSender.Messages);

        AssertGenericSuccess(await RequestAsync(supplier.Email));
        Assert.Contains(fixture.PasswordResetEmailSender.Messages, message => message.ToAddress == supplier.Email);
        AssertGenericSuccess(await RequestAsync(fixture.AdminEmail));
        Assert.Contains(fixture.PasswordResetEmailSender.Messages, message => message.ToAddress == fixture.AdminEmail);

        var missingResponse = await RequestBodyAsync(new { });
        Assert.Equal(HttpStatusCode.BadRequest, missingResponse.StatusCode);
        var invalidResponse = await RequestBodyAsync(new { email = "not-an-email" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);

        var unknownResponse = await RequestAsync($"unknown-{Guid.NewGuid():N}@integration.test");
        AssertGenericSuccess(unknownResponse);
        var inactiveResponse = await RequestAsync(inactive.Email);
        AssertGenericSuccess(inactiveResponse);
        var googleOnlyResponse = await RequestAsync(googleOnly.Email);
        AssertGenericSuccess(googleOnlyResponse);

        fixture.PasswordResetEmailSender.FailDelivery = true;
        var failureResponse = await RequestAsync(deliveryFailure.Email);
        AssertGenericSuccess(failureResponse);
        fixture.PasswordResetEmailSender.FailDelivery = false;

        AssertGenericSuccess(await RequestAsync(pendingSupplier.Email));
        AssertGenericSuccess(await RequestAsync(rejectedSupplier.Email));

        await AssertBuyerStateUnchangedAsync(buyer.UserId, initialState);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(SupplierApprovalStatus.Pending,
                (await db.Suppliers.SingleAsync(item => item.ApplicationUserId == pendingSupplier.UserId)).ApprovalStatus);
            Assert.Equal(SupplierApprovalStatus.Rejected,
                (await db.Suppliers.SingleAsync(item => item.ApplicationUserId == rejectedSupplier.UserId)).ApprovalStatus);
            Assert.Null((await db.Users.SingleAsync(user => user.Id == googleOnly.UserId)).PasswordHash);
        }

        for (var index = 0; index < 8; index++)
        {
            AssertGenericSuccess(await RequestAsync($"rate-limit-{index}-{Guid.NewGuid():N}@integration.test"));
        }

        var rateLimited = await RequestAsync($"rate-limit-final-{Guid.NewGuid():N}@integration.test");
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimited.StatusCode);
        var routes = GetApiRoutes();
        Assert.Equal(routes.Length, routes.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(146, routes.Length);
        Assert.Contains("GET API/BIDDING/OPERATIONS/{OPERATIONID:GUID}", routes);
        Assert.Contains("GET API/ASSISTANT/CONVERSATIONS/{CONVERSATIONID:GUID}", routes);
        Assert.Contains("DELETE API/SUPPLIER/PRODUCTS/{PRODUCTID:INT}/IMAGES/{IMAGEID:INT}", routes);
        Assert.Contains("PUT API/SUPPLIER/PRODUCTS/{PRODUCTID:INT}/IMAGES/ORDER", routes);
        Assert.Contains("GET API/PRODUCTS/{PRODUCTID:INT}/IMAGES/{IMAGEID:INT}", routes);
        Assert.Contains("GET API/PRODUCTS/{PRODUCTID:INT}/REVIEWS", routes);
        Assert.Contains("GET API/ORDERS/{ORDERID:GUID}/REVIEWS/{PRODUCTID:INT}", routes);
        Assert.Contains("GET API/SUPPLIER/COLLECTION-INFORMATION", routes);
        Assert.Contains("GET API/BUYER/BIDDING/REQUESTS/V2", routes);
        Assert.Contains("GET API/BUYER/BIDDING/REQUESTS/V2/{ID:LONG}", routes);
        Assert.Contains("GET API/CHECKOUT/OUTCOME", routes);
        Assert.Contains("POST API/BUYER/BIDDING/REQUESTS/V2", routes);
        Assert.Contains("PUT API/BUYER/BIDDING/REQUESTS/V2/{ID:LONG}", routes);
        Assert.Contains("DELETE API/BUYER/BIDDING/REQUESTS/V2/{ID:LONG}", routes);
        Assert.Contains("POST API/BUYER/BIDDING/REQUESTS/V2/{ID:LONG}/PUBLISH", routes);
        Assert.Contains("POST API/BUYER/BIDDING/REQUESTS/V2/{ID:LONG}/CANCEL", routes);
        Assert.Contains("POST API/BUYER/BIDDING/REQUESTS/V2/{ID:LONG}/EXTEND", routes);
        Assert.Contains("GET API/SUPPLIER/BIDDING/REQUESTS/V2", routes);
        Assert.Contains("GET API/SUPPLIER/BIDDING/REQUESTS/V2/{ID:LONG}", routes);
        Assert.Contains("POST API/SUPPLIER/BIDDING/REQUESTS/V2/{ID:LONG}/BIDS", routes);
        Assert.Contains("GET API/SUPPLIER/BIDDING/BIDS/V2", routes);
        Assert.Contains("GET API/SUPPLIER/BIDDING/BIDS/V2/{ID:LONG}", routes);
        Assert.Contains("PUT API/SUPPLIER/BIDDING/BIDS/V2/{ID:LONG}", routes);
        Assert.Contains("POST API/SUPPLIER/BIDDING/BIDS/V2/{ID:LONG}/WITHDRAW", routes);
        Assert.Contains("POST API/ORDERS/{ORDERID:GUID}/REVIEW", routes);
        Assert.Contains("PUT API/REVIEWS/{REVIEWID:LONG}", routes);
        Assert.Contains("DELETE API/REVIEWS/{REVIEWID:LONG}", routes);
        Assert.Single(routes, route => route == "POST API/AUTH/PASSWORD-RESET");
        Assert.Single(routes, route => route == "POST API/AUTH/PASSWORD-RESET/CONFIRM");
        Assert.Single(routes, route => route == "GET API/ADMIN/PROFILE");
        Assert.Single(routes, route => route == "PUT API/ADMIN/PROFILE");
        Assert.Single(routes, route => route == "GET API/ADMIN/PRODUCTS/IMAGES/PENDING");
        Assert.Single(routes, route => route == "GET API/ADMIN/PRODUCTS/{PRODUCTID:INT}/IMAGES/{IMAGEID:INT}");
        Assert.Single(routes, route => route == "PUT API/ADMIN/PRODUCTS/{PRODUCTID:INT}/IMAGES/{IMAGEID:INT}/MODERATION-STATUS");
    }

    private async Task<TestHttpResponse> RequestAsync(string email) =>
        await RequestBodyAsync(new { email });

    private async Task<TestHttpResponse> RequestBodyAsync(object body)
    {
        using var response = await fixture.Client.PostAsJsonAsync("/api/auth/password-reset", body);
        return new TestHttpResponse(
            response.StatusCode,
            await response.Content.ReadAsStringAsync());
    }

    private static void AssertGenericSuccess(TestHttpResponse response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            PasswordResetResponse.GenericMessage,
            System.Text.Json.JsonDocument.Parse(response.Body).RootElement.GetProperty("message").GetString());
    }

    private async Task<(string? PasswordHash, long TokenVersion, string? SecurityStamp, int SessionCount)>
        ReadBuyerStateAsync(Guid userId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(candidate => candidate.Id == userId);
        var sessions = await db.AuthSessions.CountAsync(session => session.UserId == userId);
        return (user.PasswordHash, user.TokenVersion, user.SecurityStamp, sessions);
    }

    private async Task AssertBuyerStateUnchangedAsync(
        Guid userId,
        (string? PasswordHash, long TokenVersion, string? SecurityStamp, int SessionCount) initialState)
    {
        var currentState = await ReadBuyerStateAsync(userId);
        Assert.Equal(initialState, currentState);
    }

    private async Task<(Guid UserId, string Email)> CreateGoogleOnlyUserAsync()
    {
        var email = $"google-only-{Guid.NewGuid():N}@integration.test";
        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync(UserRoles.Buyer))
        {
            EnsureIdentitySuccess(await roles.CreateAsync(new IdentityRole<Guid>(UserRoles.Buyer)), "create Buyer role");
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            IsActive = true
        };
        EnsureIdentitySuccess(await userManager.CreateAsync(user), "create synthetic Google-only account");
        EnsureIdentitySuccess(await userManager.AddToRoleAsync(user, UserRoles.Buyer), "assign Buyer role");
        EnsureIdentitySuccess(await userManager.AddLoginAsync(
            user, new UserLoginInfo("Google", $"synthetic-{user.Id:N}", "Google")), "attach synthetic Google login");
        return (user.Id, email);
    }

    private static void EnsureIdentitySuccess(IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Unable to {operation}: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }
    }

    private string[] GetApiRoutes()
    {
        return fixture.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints
            .OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var methods = endpoint.Metadata
                    .GetMetadata<Microsoft.AspNetCore.Routing.IHttpMethodMetadata>()?.HttpMethods ?? [];
                return methods.Select(method => $"{method.ToUpperInvariant()} {endpoint.RoutePattern.RawText?.ToUpperInvariant()}");
            })
            .ToArray();
    }

    private sealed record TestHttpResponse(HttpStatusCode StatusCode, string Body);
}

public sealed class SyntheticPasswordResetFlowIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task InMemoryResetEmailCompletesSyntheticRequestAndConfirmationFlow()
    {
        fixture.PasswordResetEmailSender.Clear();
        var account = await fixture.CreateUserAsync(UserRoles.Buyer);
        await using (var setup = fixture.Services.CreateAsyncScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Buyers.Add(new Ecommerce_Backend.Domain.Entities.Buyer.Buyer
                { ApplicationUserId = account.UserId, FullName = "Synthetic Reset Buyer" });
            await db.SaveChangesAsync();
        }

        using var request = await fixture.Client.PostAsJsonAsync("/api/auth/password-reset", new { email = account.Email });
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        var requestBody = await request.Content.ReadAsStringAsync();
        var email = Assert.Single(fixture.PasswordResetEmailSender.Messages);
        Assert.Equal(account.Email, email.ToAddress);
        var resetLink = email.TextBody.Split("\n\n", StringSplitOptions.None).Last();
        var query = QueryHelpers.ParseQuery(new Uri(resetLink).Query);
        var token = query["token"].ToString();
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.DoesNotContain(token, requestBody, StringComparison.Ordinal);

        const string newPassword = "SyntheticResetPassword-2026!";
        using var confirmation = await fixture.Client.PostAsJsonAsync(
            "/api/auth/password-reset/confirm",
            new { email = account.Email, token, newPassword, confirmPassword = newPassword });
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        var confirmationBody = await confirmation.Content.ReadAsStringAsync();
        Assert.Contains(PasswordResetConfirmResponse.SuccessMessage, confirmationBody, StringComparison.Ordinal);
        Assert.DoesNotContain(token, confirmationBody, StringComparison.Ordinal);

        await using var scope = fixture.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(account.UserId.ToString("D"));
        Assert.NotNull(user);
        Assert.True(await userManager.CheckPasswordAsync(user, newPassword));
    }

}
