using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Controllers.Auth;
using Ecommerce_Backend.Infrastructure.ExternalServices.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class PasswordResetControllerTests
{
    [Fact]
    public void EndpointsAreAnonymousAndRateLimited()
    {
        foreach (var name in new[] { nameof(AuthController.ForgotPassword), nameof(AuthController.ResetPassword) })
        {
            var method = typeof(AuthController).GetMethod(name)!;
            Assert.Single(method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), false));
            var limit = Assert.Single(method.GetCustomAttributes(typeof(EnableRateLimitingAttribute), false)
                .Cast<EnableRateLimitingAttribute>());
            Assert.Equal("PasswordReset", limit.PolicyName);
        }
    }

    [Theory]
    [InlineData(PasswordResetRequestResult.Accepted)]
    [InlineData(PasswordResetRequestResult.EmailUnavailable)]
    public async Task ForgotPasswordUsesTheSameGenericResponseForDeliveryOutcomes(
        PasswordResetRequestResult outcome)
    {
        var controller = CreateController(new StubPasswordResetService { RequestResult = outcome });
        var action = await controller.ForgotPassword(
            new ForgotPasswordRequest { Email = "synthetic@example.invalid" },
            new StubPasswordResetService { RequestResult = outcome },
            default);
        var result = Assert.IsType<OkObjectResult>(action.Result);

        var response = Assert.IsType<MessageResponse>(result.Value);
        Assert.Equal("If an eligible account exists, password reset instructions will be sent.", response.Message);
    }

    [Fact]
    public async Task InvalidResetOutcomeDoesNotExposeTokenOrAccountDetails()
    {
        var service = new StubPasswordResetService
        {
            ConfirmationResult = PasswordResetConfirmationResult.InvalidToken
        };
        var controller = CreateController(service);
        var action = await controller.ResetPassword(new ResetPasswordRequest(), service, default);
        var result = Assert.IsType<ObjectResult>(action.Result);

        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(result.Value);
        Assert.DoesNotContain("token", problem.Title!, StringComparison.OrdinalIgnoreCase);
        Assert.Null(problem.Detail);
    }

    [Fact]
    public void PasswordResetOptionsRequireHttpsAndBoundedLifetime()
    {
        var options = new PasswordResetOptions { FrontendResetUrl = "http://localhost/reset-password" };
        Assert.False(options.IsValid(out _));

        options.FrontendResetUrl = "https://localhost/reset-password";
        options.TokenLifetimeMinutes = 30;
        Assert.True(options.IsValid(out _));
    }

    [Fact]
    public async Task MissingSmtpConfigurationFailsClosedWithoutSending()
    {
        var sender = new SmtpEmailSender(Options.Create(new EmailOptions()));
        await Assert.ThrowsAsync<EmailDeliveryUnavailableException>(() => sender.SendAsync(
            "synthetic@example.invalid", "subject", "text", "<p>html</p>"));
    }

    private static AuthController CreateController(IPasswordResetService service)
    {
        var controller = new AuthController(
            new StubGoogleChallengeService(),
            new ConfigurationBuilder().Build(),
            NullLogger<AuthController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Scheme = "https";
        return controller;
    }

    private sealed class StubPasswordResetService : IPasswordResetService
    {
        public PasswordResetRequestResult RequestResult { get; init; } = PasswordResetRequestResult.Accepted;
        public PasswordResetConfirmationResult ConfirmationResult { get; init; } = PasswordResetConfirmationResult.Succeeded;

        public Task<PasswordResetRequestResult> RequestAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(RequestResult);

        public Task<PasswordResetConfirmationResult> ResetAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(ConfirmationResult);
    }

    private sealed class StubGoogleChallengeService : IGoogleChallengeService
    {
        public Task<GoogleChallengeCreationResult> CreateAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> TryConsumeAsync(string? verifiedNonce, string? browserBindingValue, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
