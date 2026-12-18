using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Controllers.Admin;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

// This host exercises MVC authorization and model binding with synthetic identities and
// a stub repository. It does not start Program or register any database services.
public sealed class AdminProductDiscoveryHttpTests
{
    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Buyer", HttpStatusCode.Forbidden)]
    [InlineData("Supplier", HttpStatusCode.Forbidden)]
    [InlineData("Admin", HttpStatusCode.OK)]
    public async Task ListingRequiresAdmin(string? role, HttpStatusCode expected)
    {
        using var server = CreateServer();
        using var client = server.CreateClient();
        if (role is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", role);
        using var response = await client.GetAsync("/api/admin/products");
        Assert.Equal(expected, response.StatusCode);
        if (role == "Admin")
        {
            var result = await response.Content.ReadFromJsonAsync<AdminProductDiscoveryPage>();
            Assert.NotNull(result);
            Assert.Empty(result.Items);
        }
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("productStatus=Pending")]
    [InlineData("moderationStatus=Rejected")]
    [InlineData("categoryId=0")]
    [InlineData("supplierId=0")]
    public async Task InvalidQueriesReturnBadRequest(string query)
    {
        using var server = CreateServer();
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", "Admin");
        using var response = await client.GetAsync("/api/admin/products?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task ValidQueryReachesRepositoryWithBoundFilters(int pageSize)
    {
        using var server = CreateServer();
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", "Admin");
        using var response = await client.GetAsync($"/api/admin/products?page=2&pageSize={pageSize}&productStatus=Draft&moderationStatus=Suspended&categoryId=3&supplierId=4&search=camera");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var query = Assert.IsAssignableFrom<RepositoryProxy>(server.Services.GetRequiredService<IProductRepository>()).LastQuery;
        Assert.NotNull(query);
        Assert.Equal(2, query.Page);
        Assert.Equal(pageSize, query.PageSize);
        Assert.Equal("Draft", query.ProductStatus);
        Assert.Equal("Suspended", query.ModerationStatus);
        Assert.Equal(3, query.CategoryId);
        Assert.Equal(4, query.SupplierId);
        Assert.Equal("camera", query.Search);
    }

    private static TestServer CreateServer() => new(new WebHostBuilder()
        .ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("Test", _ => { });
            services.AddAuthorization();
            services.AddControllers().AddApplicationPart(typeof(AdminProductsController).Assembly);
            services.AddSingleton(DispatchProxy.Create<IProductRepository, RepositoryProxy>());
            services.AddSingleton(new AdminProductModerationService(null!));
            services.AddSingleton<IValidator<ProductModerationRequest>>(new InlineValidator<ProductModerationRequest>());
        })
        .Configure(app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(endpoints => endpoints.MapControllers());
        }));

    public sealed class TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header) ||
                header.Scheme != "Test" || header.Parameter is not ("Admin" or "Buyer" or "Supplier"))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "test"),
                new Claim(ClaimTypes.Role, header.Parameter)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    public class RepositoryProxy : DispatchProxy
    {
        public AdminProductDiscoveryQuery? LastQuery { get; private set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(IProductRepository.ListForAdminAsync)) throw new NotSupportedException();
            var query = (AdminProductDiscoveryQuery)args![0]!;
            LastQuery = query;
            return Task.FromResult(new AdminProductDiscoveryPage([], query.Page, query.PageSize, 0, 0));
        }
    }
}
