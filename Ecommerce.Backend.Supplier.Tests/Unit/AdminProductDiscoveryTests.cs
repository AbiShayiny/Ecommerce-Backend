using System.Reflection;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Controllers.Admin;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AdminProductDiscoveryTests
{
    [Fact]
    public void ControllerRequiresAdminRole()
    {
        var authorization = Assert.Single(typeof(AdminProductsController).GetCustomAttributes<AuthorizeAttribute>());
        Assert.Equal("Admin", authorization.Roles);
    }

    [Theory]
    [InlineData(0, 25, null, null)]
    [InlineData(1, 101, null, null)]
    [InlineData(1, 25, "Pending", null)]
    [InlineData(1, 25, null, "Rejected")]
    [InlineData(1, 25, "1", null)]
    public async Task InvalidQueriesAreRejected(int page, int size, string? lifecycle, string? moderation)
    {
        var controller = CreateController();
        var response = await controller.List(new AdminProductDiscoveryQuery { Page = page, PageSize = size,
            ProductStatus = lifecycle, ModerationStatus = moderation }, default);
        Assert.Equal(400, Assert.IsType<ObjectResult>(response.Result).StatusCode);
    }

    [Theory]
    [InlineData("Draft", "Active")]
    [InlineData("Published", "Suspended")]
    [InlineData("Deactivated", "Active")]
    public async Task ValidStatesReturnRepositoryPage(string lifecycle, string moderation)
    {
        var controller = CreateController();
        var response = await controller.List(new AdminProductDiscoveryQuery { ProductStatus = lifecycle, ModerationStatus = moderation }, default);
        var page = Assert.IsType<AdminProductDiscoveryPage>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Empty(page.Items);
    }

    private static AdminProductsController CreateController()
    {
        var products = DispatchProxy.Create<IProductRepository, RepositoryProxy>();
        return new AdminProductsController(null!, new InlineValidator<ProductModerationRequest>(), products)
        { ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() } };
    }

    public class RepositoryProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == nameof(IProductRepository.ListForAdminAsync))
            {
                var query = (AdminProductDiscoveryQuery)args![0]!;
                return Task.FromResult(new AdminProductDiscoveryPage([], query.Page, query.PageSize, 0, 0));
            }
            throw new NotSupportedException();
        }
    }
}
