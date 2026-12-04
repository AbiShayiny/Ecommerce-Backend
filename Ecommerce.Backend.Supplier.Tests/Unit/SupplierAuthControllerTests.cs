using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Controllers.Supplier;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;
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

    private static SupplierAuthController CreateController(ISupplierLoginService service)
    {
        var controller = new SupplierAuthController(
            service, NullLogger<SupplierAuthController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Scheme = "https";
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
