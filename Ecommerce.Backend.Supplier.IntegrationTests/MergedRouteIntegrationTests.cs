using Ecommerce_Backend;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class MergedRouteIntegrationTests
{
    [Fact]
    public async Task MergedControllersExposeSeventySevenDistinctApisWithoutDuplicateRoutes()
    {
        using var factory = new RouteInspectionWebApplicationFactory();
        using var client = factory.CreateIsolatedClient();
        var missing = await client.PostAsJsonAsync("/api/auth/password-reset", new { });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        var invalid = await client.PostAsJsonAsync(
            "/api/auth/password-reset", new { email = "not-an-email" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        for (var index = 0; index < 18; index++)
        {
            using var response = await client.PostAsJsonAsync(
                "/api/auth/password-reset", new { email = $"route-{index}@example.test" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var payload = await response.Content.ReadFromJsonAsync<PasswordResetResponse>();
            Assert.Equal(PasswordResetResponse.GenericMessage, payload?.Message);
        }

        using var rateLimited = await client.PostAsJsonAsync(
            "/api/auth/password-reset", new { email = "route-final@example.test" });
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimited.StatusCode);

        for (var index = 0; index < 30; index++)
        {
            using var confirmation = await client.PostAsJsonAsync("/api/auth/password-reset/confirm", new
            {
                email = $"confirm-{index}@example.test",
                token = "synthetic-token",
                newPassword = "NewPasswordLongEnough-2026!",
                confirmPassword = "NewPasswordLongEnough-2026!"
            });
            Assert.Equal(HttpStatusCode.BadRequest, confirmation.StatusCode);
        }

        using var confirmRateLimited = await client.PostAsJsonAsync("/api/auth/password-reset/confirm", new
        {
            email = "confirm-final@example.test",
            token = "synthetic-token",
            newPassword = "NewPasswordLongEnough-2026!",
            confirmPassword = "NewPasswordLongEnough-2026!"
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, confirmRateLimited.StatusCode);

        using var anonymousAssistant = await client.PostAsJsonAsync("/api/assistant/conversations", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousAssistant.StatusCode);
        Assert.True(anonymousAssistant.Headers.CacheControl?.NoStore);
        using var anonymousAssistantHistory = await client.GetAsync(
            $"/api/assistant/conversations/{Guid.NewGuid():D}");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousAssistantHistory.StatusCode);
        Assert.True(anonymousAssistantHistory.Headers.CacheControl?.NoStore);

        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
                return methods.Select(method => (Method: method, Pattern: endpoint.RoutePattern.RawText ?? string.Empty));
            })
            .ToArray();
        var duplicates = routes.GroupBy(route => (route.Method.ToUpperInvariant(), route.Pattern.ToUpperInvariant()))
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key.Item1} {group.Key.Item2} ({group.Count()})")
            .ToArray();

        Assert.NotEmpty(routes);
        Assert.Empty(duplicates);
        Assert.Equal(77, routes.Length);
        Assert.Single(routes, route => string.Equals(route.Method, "POST", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/assistant/conversations", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "POST", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'),
                "api/assistant/conversations/{conversationId:guid}/messages", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'),
                "api/assistant/conversations/{conversationId:guid}", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, routes.Count(route =>
            route.Pattern.Contains("api/assistant/conversations/", StringComparison.OrdinalIgnoreCase)));
        Assert.Single(routes, route => string.Equals(route.Method, "DELETE", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/reviews/{reviewId:long}", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "PUT", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/reviews/{reviewId:long}", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "POST", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/orders/{orderId:guid}/review", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/products/{productId:int}/reviews", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "POST", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/supplier/products/{productId:int}/images", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "DELETE", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/supplier/products/{productId:int}/images/{imageId:int}", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "PUT", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/supplier/products/{productId:int}/images/order", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/products/{productId:int}/images/{imageId:int}", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "POST", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/auth/password-reset", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "POST", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/auth/password-reset/confirm", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/categories", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/admin/profile", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "PUT", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/admin/profile", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/admin/products/images/pending", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/admin/products/{productId:int}/images/{imageId:int}", StringComparison.OrdinalIgnoreCase));
        Assert.Single(routes, route => string.Equals(route.Method, "PUT", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/admin/products/{productId:int}/images/{imageId:int}/moderation-status", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class RouteInspectionWebApplicationFactory : WebApplicationFactory<Program>
    {
        private readonly string _databaseName = $"EcommerceRouteMetadata_{Guid.NewGuid():N}";
        private readonly string _storageRoot = Path.Combine(
            Path.GetTempPath(), $"EcommerceRouteMetadata_{Guid.NewGuid():N}");
        private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

        internal HttpClient CreateIsolatedClient()
        {
            using (OverrideProcessEnvironmentForStartup())
            {
                return CreateClient(new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost"),
                    AllowAutoRedirect = false
                });
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("IntegrationTesting");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.Sources.Clear();
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:EcommerceDatabase"] =
                        $"Server=(localdb)\\MSSQLLocalDB;Database={_databaseName};Integrated Security=True;Encrypt=True;TrustServerCertificate=True",
                    ["Jwt:Issuer"] = "route-metadata-tests",
                    ["Jwt:Audience"] = "route-metadata-client",
                    ["Jwt:SigningKey"] = _signingKey,
                    ["SupplierIdentityDocumentStorage:RootPath"] = _storageRoot,
                    ["GoogleAuth:AllowedOrigin"] = "https://route-metadata.test",
                    ["AuthSession:AllowedOrigin"] = "https://route-metadata.test",
                    ["PasswordReset:FrontendResetUrl"] = "https://route-metadata.test/reset-password"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IPasswordResetRequestService>();
                services.AddScoped<IPasswordResetRequestService, StubPasswordResetRequestService>();
                services.RemoveAll<IPasswordResetConfirmationService>();
                services.AddScoped<IPasswordResetConfirmationService, StubPasswordResetConfirmationService>();
            });
        }

        internal IDisposable OverrideProcessEnvironmentForStartup()
        {
            return new ProcessEnvironmentScope(new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "IntegrationTesting",
                ["ASPNETCORE_ENVIRONMENT"] = "IntegrationTesting",
                ["ConnectionStrings__EcommerceDatabase"] =
                    $"Server=(localdb)\\MSSQLLocalDB;Database={_databaseName};Integrated Security=True;Encrypt=True;TrustServerCertificate=True",
                ["Jwt__Issuer"] = "route-metadata-tests",
                ["Jwt__Audience"] = "route-metadata-client",
                ["Jwt__SigningKey"] = _signingKey,
                ["SupplierIdentityDocumentStorage__RootPath"] = _storageRoot,
                ["GoogleAuth__AllowedOrigin"] = "https://route-metadata.test",
                ["AuthSession__AllowedOrigin"] = "https://route-metadata.test"
            });
        }

        private sealed class ProcessEnvironmentScope : IDisposable
        {
            private readonly Dictionary<string, string?> _previous = new(StringComparer.OrdinalIgnoreCase);
            private bool _disposed;

            public ProcessEnvironmentScope(IReadOnlyDictionary<string, string?> replacements)
            {
                foreach (var (name, value) in replacements)
                {
                    _previous[name] = Environment.GetEnvironmentVariable(name);
                    Environment.SetEnvironmentVariable(name, value);
                }
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                foreach (var (name, value) in _previous)
                {
                    Environment.SetEnvironmentVariable(name, value);
                }

                _disposed = true;
            }
        }

        private sealed class StubPasswordResetRequestService : IPasswordResetRequestService
        {
            public Task RequestAsync(string email, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }
        }

        private sealed class StubPasswordResetConfirmationService : IPasswordResetConfirmationService
        {
            public Task<PasswordResetConfirmationResult> ConfirmAsync(
                string email,
                string token,
                string newPassword,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(PasswordResetConfirmationResult.InvalidReset());
            }
        }
    }
}
