using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Controllers.Supplier;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierAuthControllerTests
{
    [Fact]
    public void LoginIsAnonymousAndUsesDedicatedRateLimitPolicy()
    {
        var method = typeof(SupplierAuthController).GetMethod(nameof(SupplierAuthController.Login))!;

        Assert.Single(method.GetCustomAttributes(typeof(AllowAnonymousAttribute), false));
        var rateLimit = Assert.IsType<EnableRateLimitingAttribute>(
            method.GetCustomAttributes(typeof(EnableRateLimitingAttribute), false).Single());
        Assert.Equal("SupplierPasswordLogin", rateLimit.PolicyName);
    }

    [Fact]
    public async Task InvalidCredentialsReturnGenericUnauthorizedProblem()
    {
        var controller = CreateController(new StubSupplierLoginService(
            new SupplierLoginResult(SupplierLoginOutcome.InvalidCredentials,
                RejectionReason: null)));

        var result = Assert.IsType<ObjectResult>(await controller.Login(new LoginRequest(), default));

        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(result.Value);
        Assert.Equal("Authentication failed.", problem.Title);
        Assert.DoesNotContain("reason", problem.Detail ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectedOutcomeReturnsForbiddenWithReason()
    {
        var controller = CreateController(new StubSupplierLoginService(
            new SupplierLoginResult(SupplierLoginOutcome.Rejected,
                RejectionReason: "Incomplete documents.")));

        var result = Assert.IsType<ObjectResult>(await controller.Login(new LoginRequest(), default));

        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        var rejection = Assert.IsType<SupplierLoginRejectionResponse>(result.Value);
        Assert.Equal("Incomplete documents.", rejection.RejectionReason);
    }

    [Fact]
    public async Task PendingOutcomeReturnsApprovalPendingWithoutToken()
    {
        var controller = CreateController(new StubSupplierLoginService(
            new SupplierLoginResult(SupplierLoginOutcome.Pending)));

        var result = Assert.IsType<ObjectResult>(await controller.Login(new LoginRequest(), default));

        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.IsType<SupplierLoginPendingResponse>(result.Value);
    }

    [Fact]
    public async Task RejectedOutcomeWithoutReasonDoesNotExposeRejectionDetails()
    {
        var controller = CreateController(new StubSupplierLoginService(
            new SupplierLoginResult(SupplierLoginOutcome.Rejected)));

        var result = Assert.IsType<ObjectResult>(await controller.Login(new LoginRequest(), default));

        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        Assert.IsType<ProblemDetails>(result.Value);
    }

    [Fact]
    public async Task SuccessfulLoginWritesOneSecureCookieWithoutExposingCredentialInResponse()
    {
        var response = new LoginResponse(Guid.NewGuid(), "Supplier", "access-token", "Bearer", 900);
        var controller = CreateController(new StubSupplierLoginService(new SupplierLoginResult(
            SupplierLoginOutcome.Authenticated, response, RefreshCredential: "synthetic-secret",
            RefreshExpiresAtUtc: DateTimeOffset.UtcNow.AddDays(1))));
        var result = Assert.IsType<OkObjectResult>(await controller.Login(new LoginRequest(), default));
        Assert.Same(response, result.Value);
        var cookie = Assert.Single(controller.Response.Headers.SetCookie);
        Assert.Contains("__Host-refresh=synthetic-secret", cookie);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic-secret", System.Text.Json.JsonSerializer.Serialize(result.Value));
    }

    [Theory]
    [InlineData(null, "1")]
    [InlineData("http://integration.test", "1")]
    [InlineData("https://evil.test", "1")]
    [InlineData("https://integration.test", null)]
    [InlineData("https://integration.test", "0")]
    [InlineData("https://integration.test", "1,1")]
    public async Task UntrustedRequestIsRejectedBeforeService(string? origin, string? csrf)
    {
        var service = new CountingService();
        var controller = CreateController(service);
        controller.Request.Headers.Origin = origin;
        controller.Request.Headers["X-CSRF-Protection"] = csrf;
        var result = Assert.IsType<StatusCodeResult>(await controller.Login(new LoginRequest(), default));
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(0, service.Calls);
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

    [Fact]
    public async Task DuplicateCsrfHeadersAreRejectedBeforeService()
    {
        var service = new CountingService();
        var controller = CreateController(service);
        controller.Request.Headers["X-CSRF-Protection"] = new Microsoft.Extensions.Primitives.StringValues(new[] { "1", "1" });
        var result = Assert.IsType<StatusCodeResult>(await controller.Login(new LoginRequest(), default));
        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Equal(0, service.Calls);
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

    [Theory]
    [InlineData(SupplierLoginOutcome.InvalidCredentials)]
    [InlineData(SupplierLoginOutcome.Pending)]
    [InlineData(SupplierLoginOutcome.Rejected)]
    public async Task UnsuccessfulLoginDoesNotReplaceExistingCookie(SupplierLoginOutcome outcome)
    {
        var controller = CreateController(new StubSupplierLoginService(new SupplierLoginResult(
            outcome, RejectionReason: outcome == SupplierLoginOutcome.Rejected ? "Synthetic reason" : null)));
        controller.Request.Headers.Cookie = "__Host-refresh=unrelated-session";
        await controller.Login(new LoginRequest(), default);
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

    private sealed class CountingService : ISupplierLoginService
    {
        public int Calls { get; private set; }
        public Task<SupplierLoginResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new SupplierLoginResult(SupplierLoginOutcome.InvalidCredentials));
        }
    }

    private static SupplierAuthController CreateController(ISupplierLoginService service)
    {
        var controller = new SupplierAuthController(
            service, NullLogger<SupplierAuthController>.Instance, new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["AuthSession:AllowedOrigin"] = "https://integration.test" }).Build())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Scheme = "https";
        controller.Request.Headers.Origin = "https://integration.test";
        controller.Request.Headers["X-CSRF-Protection"] = "1";
        return controller;
    }

    private sealed class StubSupplierLoginService(SupplierLoginResult result) : ISupplierLoginService
    {
        public Task<SupplierLoginResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(result);
        }
    }
}
