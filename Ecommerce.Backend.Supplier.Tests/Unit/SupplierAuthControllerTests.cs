using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Controllers.Supplier;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierAuthControllerTests
{
    [Fact]
    public async Task SuccessfulLoginWritesSecureHttpOnlyRefreshCookie()
    {
        var login = new LoginResponse(Guid.NewGuid(), "Supplier", "access", "Bearer", 60);
        var controller = CreateController(new StubSupplierLoginService(new SupplierLoginResult(
            SupplierLoginOutcome.Authenticated, login, RefreshCredential: "secret",
            RefreshExpiresAtUtc: DateTimeOffset.UtcNow.AddDays(1))));

        var response = Assert.IsType<OkObjectResult>(await controller.Login(new LoginRequest(), default));
        Assert.Same(login, response.Value);
        var cookie = controller.Response.Headers.SetCookie.ToString();
        Assert.Contains("__Host-refresh=secret", cookie);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("http", "http://localhost:4200", "1", 400)]
    [InlineData("https", "https://untrusted.example", "1", 403)]
    [InlineData("https", "http://localhost:4200", "", 403)]
    [InlineData("https", "http://localhost:4200", "invalid", 403)]
    public async Task RejectsUntrustedSessionRequests(string scheme, string origin, string csrf, int status)
    {
        var controller = CreateController(new StubSupplierLoginService(new SupplierLoginResult(SupplierLoginOutcome.InvalidCredentials)));
        controller.Request.Scheme = scheme;
        controller.Request.Headers.Origin = origin;
        controller.Request.Headers["X-CSRF-Protection"] = csrf;
        var result = Assert.IsAssignableFrom<StatusCodeResult>(await controller.Login(new LoginRequest(), default));
        Assert.Equal(status, result.StatusCode);
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

    [Fact]
    public async Task MissingCsrfHeaderIsRejectedWithoutSettingCookie()
    {
        var controller = CreateController(new StubSupplierLoginService(new SupplierLoginResult(SupplierLoginOutcome.InvalidCredentials)));
        controller.Request.Headers.Remove("X-CSRF-Protection");
        var response = Assert.IsType<StatusCodeResult>(await controller.Login(new LoginRequest(), default));
        Assert.Equal(StatusCodes.Status403Forbidden, response.StatusCode);
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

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

        var result = Assert.IsType<ObjectResult>(await controller.Login(new LoginRequest
        {
            Email = "private@example.test", Password = "private-test-password"
        }, default));

        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
        var problem = Assert.IsType<ProblemDetails>(result.Value);
        Assert.Equal("Authentication failed.", problem.Title);
        Assert.DoesNotContain("reason", problem.Detail ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GenericUnauthorizedLogsOnlyReasonCodeAndRequestTraceIdentifier()
    {
        var logger = new RecordingLogger<SupplierAuthController>();
        var controller = CreateController(new StubSupplierLoginService(new SupplierLoginResult(
            SupplierLoginOutcome.InvalidCredentials, DiagnosticReasonCode: "PasswordRejected")), logger);
        controller.HttpContext.TraceIdentifier = "supplier-login-trace-test";

        var result = Assert.IsType<ObjectResult>(await controller.Login(new LoginRequest
        {
            Email = "private@example.test", Password = "private-test-password"
        }, default));
        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(result.Value);
        Assert.Equal("Authentication failed.", problem.Title);
        Assert.DoesNotContain("PasswordRejected", System.Text.Json.JsonSerializer.Serialize(problem));
        var diagnostic = Assert.Single(logger.Messages);
        Assert.Contains("PasswordRejected", diagnostic);
        Assert.Contains("supplier-login-trace-test", diagnostic);
        Assert.DoesNotContain("private@example.test", diagnostic);
        Assert.DoesNotContain("private-test-password", diagnostic);
    }

    [Fact]
    public void InternalRefreshCredentialIsExcludedFromJson()
    {
        var result = new SupplierLoginResult(SupplierLoginOutcome.Authenticated,
            RefreshCredential: "sensitive-value", RefreshExpiresAtUtc: DateTimeOffset.UtcNow);
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        Assert.DoesNotContain("sensitive-value", json);
        Assert.DoesNotContain("RefreshCredential", json);
        Assert.DoesNotContain("DiagnosticReasonCode", json);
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

    private static SupplierAuthController CreateController(
        ISupplierLoginService service, ILogger<SupplierAuthController>? logger = null)
    {
        var controller = new SupplierAuthController(
            service, logger ?? NullLogger<SupplierAuthController>.Instance, new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Scheme = "https";
        controller.Request.Headers.Origin = "http://localhost:4200";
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

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
