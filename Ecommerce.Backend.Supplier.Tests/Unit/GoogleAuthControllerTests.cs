using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Controllers.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class GoogleAuthControllerTests
{
    [Fact]
    public void GoogleEndpointsAreAnonymousAndRateLimited()
    {
        foreach (var name in new[] { nameof(AuthController.CreateGoogleChallenge), nameof(AuthController.GoogleSignIn) })
        {
            var method = typeof(AuthController).GetMethod(name)!;
            Assert.Single(method.GetCustomAttributes(typeof(AllowAnonymousAttribute), false));
            var rateLimit = Assert.Single(method.GetCustomAttributes(typeof(EnableRateLimitingAttribute), false)
                .Cast<EnableRateLimitingAttribute>());
            Assert.Equal(name == nameof(AuthController.CreateGoogleChallenge) ? "GoogleChallenge" : "GoogleSignIn", rateLimit.PolicyName);
        }
    }

    [Fact]
    public async Task ChallengeReturnsNonceAndSecureBrowserBindingCookie()
    {
        var controller = CreateController();
        controller.Request.Headers.Origin = "https://localhost:4200";
        var result = Assert.IsType<OkObjectResult>((await controller.CreateGoogleChallenge(default)).Result);

        var response = Assert.IsType<GoogleChallengeResponse>(result.Value);
        Assert.Equal(43, response.Nonce.Length);
        var setCookie = Assert.Single(controller.Response.Headers.SetCookie.ToArray());
        Assert.Contains("__Host-google-challenge=", setCookie, StringComparison.Ordinal);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GoogleSignInMapsInvalidBackendCredentialToGenericUnauthorized()
    {
        var service = new StubGoogleBuyerSignInService { Result = null };
        var controller = CreateController(service);
        controller.Request.Headers.Origin = "https://localhost:4200";
        controller.Request.Headers.Cookie = "__Host-google-challenge=browser-binding";

        var action = await controller.GoogleSignIn(new GoogleLoginRequest { Credential = "invalid" }, default);
        var result = Assert.IsType<ObjectResult>(action.Result);

        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        Assert.Equal("Authentication failed.", Assert.IsType<ProblemDetails>(result.Value).Title);
        Assert.DoesNotContain("credential", Assert.IsType<ProblemDetails>(result.Value).Detail ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GoogleSignInRejectsUnexpectedOriginBeforeCallingBackend()
    {
        var service = new StubGoogleBuyerSignInService();
        var controller = CreateController(service);
        controller.Request.Headers.Origin = "https://attacker.example";

        var action = await controller.GoogleSignIn(new GoogleLoginRequest { Credential = "synthetic" }, default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<StatusCodeResult>(action.Result).StatusCode);
        Assert.Equal(0, service.Calls);
    }

    private static AuthController CreateController(IGoogleBuyerSignInService? signIn = null)
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddControllers();
        var services = serviceCollection
            .AddSingleton(signIn ?? new StubGoogleBuyerSignInService())
            .BuildServiceProvider();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GoogleAuth:AllowedOrigin"] = "https://localhost:4200"
            })
            .Build();
        var controller = new AuthController(
            new StubGoogleChallengeService(), configuration,
            NullLogger<AuthController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { RequestServices = services }
            }
        };
        controller.Request.Scheme = "https";
        return controller;
    }

    private sealed class StubGoogleChallengeService : IGoogleChallengeService
    {
        public Task<GoogleChallengeCreationResult> CreateAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new GoogleChallengeCreationResult
            {
                Nonce = new string('n', 43),
                BrowserBindingValue = new string('b', 43),
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(5)
            });

        public Task<bool> TryConsumeAsync(string? verifiedNonce, string? browserBindingValue, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class StubGoogleBuyerSignInService : IGoogleBuyerSignInService
    {
        public GoogleBuyerSignInResult? Result { get; init; }
        public int Calls { get; private set; }

        public Task<GoogleBuyerSignInResult?> SignInAsync(string? credential, string? browserBindingValue, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Result);
        }
    }
}
