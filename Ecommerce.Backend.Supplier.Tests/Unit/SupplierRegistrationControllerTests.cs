using Ecommerce.Backend.Supplier.Tests.TestDoubles;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Controllers.Supplier;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierRegistrationControllerTests
{
    [Theory]
    [InlineData(SupplierRegistrationOutcome.Succeeded, 201)]
    [InlineData(SupplierRegistrationOutcome.InvalidRequest, 400)]
    [InlineData(SupplierRegistrationOutcome.InvalidCategories, 400)]
    [InlineData(SupplierRegistrationOutcome.InvalidDocuments, 400)]
    [InlineData(SupplierRegistrationOutcome.Conflict, 409)]
    [InlineData(SupplierRegistrationOutcome.Busy, 503)]
    [InlineData(SupplierRegistrationOutcome.ReconciliationRequired, 503)]
    public async Task MapsOutcomesWithoutExposingOperationKeysOrMetadata(SupplierRegistrationOutcome outcome, int code)
    {
        var controller = Controller(new StubRegistration { Outcome = outcome });
        var result = Assert.IsAssignableFrom<ObjectResult>(await controller.Register(RegistrationFixture.Request(), default));
        Assert.Equal(code, result.StatusCode);
        if (code == 201) Assert.IsType<RegisterSupplierResponse>(result.Value);
    }

    [Fact]
    public async Task NonHttpsRequestNeverCallsRegistration()
    {
        var service = new StubRegistration(); var controller = Controller(service);
        controller.Request.Scheme = "http";
        Assert.IsType<BadRequestResult>(await controller.Register(RegistrationFixture.Request(), default));
        Assert.Equal(0, service.Calls);
    }

    [Fact]
    public async Task UncertainCommitReturnsUnavailableWithoutExceptionDetails()
    {
        var failure = new IOException("sensitive details");
        failure.Data[SupplierRegistrationPersistence.UncertainCommitKey] = Guid.NewGuid();
        var controller = Controller(new StubRegistration { Failure = failure });
        var result = Assert.IsAssignableFrom<ObjectResult>(await controller.Register(RegistrationFixture.Request(), default));
        Assert.Equal(503, result.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(result.Value);
        Assert.Null(problem.Detail);
        Assert.DoesNotContain("sensitive", problem.Title!);
    }

    [Fact]
    public void NewAccountEndpointIsExplicitlyAnonymousAndMultipart()
    {
        var method = typeof(SupplierRegistrationController).GetMethod("Register")!;
        Assert.Single(method.GetCustomAttributes(typeof(AllowAnonymousAttribute), false));
        Assert.Single(method.GetCustomAttributes(typeof(ConsumesAttribute), false));
        Assert.Single(method.GetCustomAttributes(typeof(RequestSizeLimitAttribute), false));
        Assert.Equal("register", Assert.Single(method.GetCustomAttributes(typeof(HttpPostAttribute), false)
            .Cast<HttpPostAttribute>()).Template);
        Assert.Equal("api/supplier", Assert.Single(typeof(SupplierRegistrationController)
            .GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>()).Template);
    }

    [Fact]
    public async Task ReapplicationIsAnonymousAndMapsCredentialAndStatusOutcomesWithoutIssuingTokens()
    {
        var service = new StubReapplication
        {
            Result = new SupplierReapplicationResult(SupplierReapplicationOutcome.Accepted)
            {
                Response = new SupplierReapplicationResponse(
                    Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Pending,
                    DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc))
            }
        };
        var controller = Controller(new StubRegistration(), service);
        var response = Assert.IsType<OkObjectResult>(await controller.Reapply(new ReapplySupplierRequest
        {
            AccountEmail = "supplier@example.test",
            Password = "synthetic-password",
            CategoryIds = [1]
        }, default));
        Assert.IsType<SupplierReapplicationResponse>(response.Value);
        Assert.DoesNotContain("token", string.Join(',', response.Value!.GetType().GetProperties().Select(p => p.Name)),
            StringComparison.OrdinalIgnoreCase);
        Assert.Single(typeof(SupplierRegistrationController).GetMethod("Reapply")!
            .GetCustomAttributes(typeof(AllowAnonymousAttribute), false));
        var reapplyMethod = typeof(SupplierRegistrationController).GetMethod("Reapply")!;
        var rateLimit = Assert.Single(reapplyMethod
            .GetCustomAttributes(typeof(EnableRateLimitingAttribute), false)
            .Cast<EnableRateLimitingAttribute>());
        Assert.Equal(Ecommerce_Backend.Controllers.Supplier.SupplierAuthController
            .SupplierPasswordLoginRateLimitPolicy, rateLimit.PolicyName);

        service.Result = new SupplierReapplicationResult(SupplierReapplicationOutcome.InvalidCredentials);
        var invalidCredentials = Assert.IsAssignableFrom<ObjectResult>(await controller.Reapply(
            new ReapplySupplierRequest { AccountEmail = "supplier@example.test", Password = "bad", CategoryIds = [1] }, default));
        Assert.Equal(StatusCodes.Status401Unauthorized, invalidCredentials.StatusCode);

        service.Result = new SupplierReapplicationResult(SupplierReapplicationOutcome.Conflict);
        var conflict = Assert.IsAssignableFrom<ObjectResult>(await controller.Reapply(
            new ReapplySupplierRequest { AccountEmail = "supplier@example.test", Password = "good", CategoryIds = [1] }, default));
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
    }

    private static SupplierRegistrationController Controller(StubRegistration service)
        => Controller(service, new StubReapplication());

    private static SupplierRegistrationController Controller(StubRegistration service, StubReapplication reapplication)
    {
        var validator = new InlineValidator<ReapplySupplierRequest>();
        validator.RuleFor(request => request.AccountEmail).NotEmpty();
        validator.RuleFor(request => request.Password).NotEmpty();
        var controller = new SupplierRegistrationController(service, reapplication, validator,
            NullLogger<SupplierRegistrationController>.Instance)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        controller.Request.Scheme = "https";
        return controller;
    }

    private sealed class StubReapplication : ISupplierReapplicationService
    {
        internal SupplierReapplicationResult Result = new(SupplierReapplicationOutcome.Accepted)
        {
            Response = new SupplierReapplicationResponse(
                Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Pending,
                DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc))
        };

        public Task<SupplierReapplicationResult> ReapplyAsync(ReapplySupplierRequest request, CancellationToken cancellationToken)
            => Task.FromResult(Result);
    }

    private sealed class StubRegistration : ISupplierRegistrationService
    {
        internal SupplierRegistrationOutcome Outcome;
        internal Exception? Failure;
        internal int Calls;
        public Task<SupplierRegistrationResult> RegisterAsync(RegisterSupplierRequest request, CancellationToken ct)
        {
            Calls++;
            if (Failure is not null) throw Failure;
            return Task.FromResult(new SupplierRegistrationResult(Outcome));
        }
    }
}
