using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class MergedRouteIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public void MergedControllersDoNotRegisterDuplicateHttpMethodRoutes()
    {
        var routes = fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints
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
        Assert.Single(routes, route => string.Equals(route.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.Pattern.TrimStart('/'), "api/categories", StringComparison.OrdinalIgnoreCase));
    }
}