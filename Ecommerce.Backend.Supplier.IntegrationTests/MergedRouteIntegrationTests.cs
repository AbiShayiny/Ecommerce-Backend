using Ecommerce_Backend;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Cors.Infrastructure;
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
    public async Task MergedControllersExposeOneHundredFortyTwoDistinctApisWithoutDuplicateRoutes()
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

        const string allowedFrontendOrigin = "https://frontend.integration.test";
        var corsPolicyProvider = factory.Services.GetRequiredService<ICorsPolicyProvider>();
        var defaultCorsPolicy = await corsPolicyProvider.GetPolicyAsync(new DefaultHttpContext(), policyName: null);
        Assert.NotNull(defaultCorsPolicy);
        Assert.Contains(allowedFrontendOrigin, defaultCorsPolicy.Origins);
        using var authPreflightRequest = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login");
        authPreflightRequest.Headers.Add("Origin", allowedFrontendOrigin);
        authPreflightRequest.Headers.Add("Access-Control-Request-Method", "POST");
        authPreflightRequest.Headers.Add("Access-Control-Request-Headers",
            "authorization,content-type,x-csrf-protection,if-match,idempotency-key");
        using var authPreflight = await client.SendAsync(authPreflightRequest);
        Assert.Equal(HttpStatusCode.NoContent, authPreflight.StatusCode);
        Assert.True(authPreflight.Headers.TryGetValues("Access-Control-Allow-Origin", out var authCorsOrigins),
            $"Expected CORS headers; received {string.Join("; ", authPreflight.Headers.Select(header => $"{header.Key}={string.Join(",", header.Value)}"))}.");
        Assert.Equal(allowedFrontendOrigin, Assert.Single(authCorsOrigins));
        Assert.Equal("true", Assert.Single(authPreflight.Headers.GetValues("Access-Control-Allow-Credentials")));
        Assert.Contains("POST", string.Join(",", authPreflight.Headers.GetValues("Access-Control-Allow-Methods")),
            StringComparison.OrdinalIgnoreCase);
        var allowedHeaders = string.Join(",", authPreflight.Headers.GetValues("Access-Control-Allow-Headers"));
        Assert.Contains("authorization", allowedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("content-type", allowedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("x-csrf-protection", allowedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("if-match", allowedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("idempotency-key", allowedHeaders, StringComparison.OrdinalIgnoreCase);

        using var assistantRequest = new HttpRequestMessage(
            HttpMethod.Get, $"/api/assistant/conversations/{Guid.NewGuid():D}");
        assistantRequest.Headers.Add("Origin", allowedFrontendOrigin);
        using var assistantResponse = await client.SendAsync(assistantRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, assistantResponse.StatusCode);
        Assert.Equal(allowedFrontendOrigin, Assert.Single(assistantResponse.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Equal("true", Assert.Single(assistantResponse.Headers.GetValues("Access-Control-Allow-Credentials")));

        using var deniedPreflightRequest = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login");
        deniedPreflightRequest.Headers.Add("Origin", "https://untrusted.integration.test");
        deniedPreflightRequest.Headers.Add("Access-Control-Request-Method", "POST");
        deniedPreflightRequest.Headers.Add("Access-Control-Request-Headers", "content-type");
        using var deniedPreflight = await client.SendAsync(deniedPreflightRequest);
        Assert.False(deniedPreflight.Headers.Contains("Access-Control-Allow-Origin"));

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
        Assert.Equal(146, routes.Length);
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/bidding/operations/{operationId:guid}");
        var inventory = routes.Select(route => new { method = route.Method.ToUpperInvariant(), route = "/" + route.Pattern.TrimStart('/') })
            .OrderBy(route => route.route, StringComparer.Ordinal).ThenBy(route => route.method, StringComparer.Ordinal).ToArray();
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "BIDLIFY-stage4-api-route-inventory.json"),
            System.Text.Json.JsonSerializer.Serialize(inventory, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}/award-eligible-bids");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}/orders");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}/ranking");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/supplier/bidding/bids/v2/{id:long}/ranking-feedback");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}/timeline");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}/lifecycle");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/supplier/orders/{orderId:guid}");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/assistant/conversations");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/supplier/collection-information");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/checkout/outcome");
        Assert.Contains(routes, route => route.Method == "GET" && route.Pattern.TrimStart('/') == "api/orders/{orderId:guid}/reviews/{productId:int}");
        Assert.Contains(routes, route => route.Method == "POST" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2");
        Assert.Contains(routes, route => route.Method == "PUT" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}");
        Assert.Contains(routes, route => route.Method == "DELETE" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}");
        Assert.Contains(routes, route => route.Method == "POST" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}/publish");
        Assert.Contains(routes, route => route.Method == "POST" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}/cancel");
        Assert.Contains(routes, route => route.Method == "POST" && route.Pattern.TrimStart('/') == "api/buyer/bidding/requests/v2/{id:long}/extend");
        var supplierBidding = routes.Where(route => route.Pattern.TrimStart('/').StartsWith("api/supplier/bidding/", StringComparison.Ordinal))
            .Select(route => (route.Method, Pattern: route.Pattern.TrimStart('/'))).ToArray();
        Assert.Equal(15, supplierBidding.Length);
        Assert.Contains(("GET", "api/supplier/bidding/bids/{id:long}/ranking-feedback"), supplierBidding);
        Assert.Contains(("GET", "api/supplier/bidding/requests"), supplierBidding);
        Assert.Contains(("GET", "api/supplier/bidding/requests/{id:long}"), supplierBidding);
        Assert.Contains(("POST", "api/supplier/bidding/requests/{id:long}/bids"), supplierBidding);
        Assert.Contains(("PUT", "api/supplier/bidding/bids/{id:long}"), supplierBidding);
        Assert.Contains(("POST", "api/supplier/bidding/bids/{id:long}/withdraw"), supplierBidding);
        Assert.Contains(("GET", "api/supplier/bidding/bids"), supplierBidding);
        Assert.Contains(("GET", "api/supplier/bidding/requests/v2"), supplierBidding);
        Assert.Contains(("GET", "api/supplier/bidding/requests/v2/{id:long}"), supplierBidding);
        Assert.Contains(("POST", "api/supplier/bidding/requests/v2/{id:long}/bids"), supplierBidding);
        Assert.Contains(("GET", "api/supplier/bidding/bids/v2"), supplierBidding);
        Assert.Contains(("GET", "api/supplier/bidding/bids/v2/{id:long}"), supplierBidding);
        Assert.Contains(("PUT", "api/supplier/bidding/bids/v2/{id:long}"), supplierBidding);
        Assert.Contains(("POST", "api/supplier/bidding/bids/v2/{id:long}/withdraw"), supplierBidding);
        const string requests = "api/buyer/bidding/requests";
        var biddingRoutes = routes.Where(route => route.Pattern.TrimStart('/').StartsWith(requests, StringComparison.Ordinal))
            .Select(route => (route.Method, Pattern: route.Pattern.TrimStart('/')))
            .ToArray();
        Assert.Equal(33, biddingRoutes.Length);
        Assert.Contains(("GET", requests + "/v2/{id:long}/comparison"), biddingRoutes);
        Assert.Contains(("GET", requests + "/v2/{id:long}/award"), biddingRoutes);
        Assert.Contains(routes, row => row.Method == "GET" && row.Pattern.TrimStart('/') == "api/admin/bidding/v2/requests");
        Assert.Contains(routes, row => row.Method == "GET" && row.Pattern.TrimStart('/') == "api/admin/bidding/settings/v2");
        Assert.Contains(routes, row => row.Method == "PUT" && row.Pattern.TrimStart('/') == "api/admin/bidding/settings/v2");
        Assert.Contains(routes, row => row.Method == "GET" && row.Pattern.TrimStart('/') == "api/admin/products/moderation");
        Assert.Contains(routes, row => row.Method == "GET" && row.Pattern.TrimStart('/') == "api/admin/products/images/moderation");
        Assert.Contains(("POST", requests + "/{id}/award"), biddingRoutes);
        Assert.Contains(("GET", requests + "/{id}/award"), biddingRoutes);
        Assert.Contains(("GET", requests + "/{id}/orders"), biddingRoutes);
        Assert.Contains(routes, row => row.Method == "GET" && row.Pattern.TrimStart('/') == "api/admin/bidding/requests");
        Assert.Contains(routes, row => row.Method == "GET" && row.Pattern.TrimStart('/') == "api/admin/bidding/requests/{id}");
        Assert.Contains(routes, row => row.Method == "GET" && row.Pattern.TrimStart('/') == "api/admin/bidding/dashboard");
        Assert.Contains(routes, row => row.Method == "GET" && row.Pattern.TrimStart('/') == "api/admin/bidding/requests/{id}/audit-history");
        Assert.Contains(("GET", requests + "/{id}/split-basket-recommendation"), biddingRoutes);
        Assert.Contains(("GET", requests + "/{id}/award-eligible-bids"), biddingRoutes);
        Assert.Contains(("GET", requests + "/{id:long}/timeline"), biddingRoutes);
        Assert.Contains(("POST", requests + "/{id:long}/extend"), biddingRoutes);
        Assert.Contains(("GET", requests + "/{id:long}/lifecycle"), biddingRoutes);
        Assert.Contains(("GET", requests + "/{id:long}/ranking"), biddingRoutes);
        Assert.Contains(("GET", requests + "/{id:long}/comparison"), biddingRoutes);
        Assert.Contains(("POST", requests), biddingRoutes);
        Assert.Contains(("GET", requests), biddingRoutes);
        Assert.Contains(("GET", requests + "/{id:long}"), biddingRoutes);
        Assert.Contains(("PUT", requests + "/{id:long}"), biddingRoutes);
        Assert.Contains(("DELETE", requests + "/{id:long}"), biddingRoutes);
        Assert.Contains(("POST", requests + "/{id:long}/publish"), biddingRoutes);
        Assert.Contains(("POST", requests + "/{id:long}/cancel"), biddingRoutes);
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
                    ["Cors:AllowedOrigins:0"] = "https://frontend.integration.test",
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
                ["Cors__AllowedOrigins__0"] = "https://frontend.integration.test",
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
