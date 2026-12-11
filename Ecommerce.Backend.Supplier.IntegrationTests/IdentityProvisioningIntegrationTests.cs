using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data.Seed;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class IdentityProvisioningIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task DevelopmentProvisioningRegistersIdentityAndSeedsRolesAndAdmin()
    {
        var build = typeof(Program).GetMethod("BuildApplication", BindingFlags.NonPublic | BindingFlags.Static)!;
        var args = new[]
        {
            "--environment", "Development",
            "--ConnectionStrings:EcommerceDatabase", fixture.GetTestConnectionString(),
            "--Jwt:SigningKey", ""
        };

        string[] roleCommand = ["--seed-roles", .. args];
        Assert.Equal(0, await Program.Main(roleCommand));
        Assert.Equal(0, await Program.Main(roleCommand));

        WebApplication app;
        try
        {
            app = (WebApplication)build.Invoke(null, [args, true, false])!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(exception.InnerException);
            throw;
        }

        await using var host = app;
        Assert.Equal("Development", host.Environment.EnvironmentName);
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        Assert.Equal(UserRoles.Buyer, (await roleManager.FindByNameAsync(UserRoles.Buyer))?.Name);
        Assert.Equal(UserRoles.Supplier, (await roleManager.FindByNameAsync(UserRoles.Supplier))?.Name);
        Assert.Equal(UserRoles.Admin, (await roleManager.FindByNameAsync(UserRoles.Admin))?.Name);

        var email = $"provisioning-{Guid.NewGuid():N}@example.test";
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var seeder = services.GetRequiredService<IdentityAdminSeeder>();
        Assert.True(await seeder.SeedAsync(email, password));
        Assert.False(await seeder.SeedAsync(email, Convert.ToHexString(RandomNumberGenerator.GetBytes(24))));

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = Assert.IsType<ApplicationUser>(await users.FindByEmailAsync(email));
        Assert.True(admin.IsActive);
        Assert.Equal(new[] { UserRoles.Admin }, await users.GetRolesAsync(admin));
        Assert.True(await users.CheckPasswordAsync(admin, password));
    }
}
