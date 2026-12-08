using System.Security.Cryptography;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.Data.Seed;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class IdentityAdminSeederIntegrationTests
    : IClassFixture<SupplierIntegrationFixture>
{
    private readonly SupplierIntegrationFixture _fixture;

    public IdentityAdminSeederIntegrationTests(SupplierIntegrationFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreatesAdminOnlyAccountAndRerunLeavesItsPasswordUnchanged()
    {
        const string email = "identity-seeder@example.test";
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var replacementPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        await using (var scope = _fixture.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var seeder = new IdentityAdminSeeder(
                services.GetRequiredService<ApplicationDbContext>(),
                services.GetRequiredService<UserManager<ApplicationUser>>(),
                services.GetRequiredService<RoleManager<IdentityRole<Guid>>>());

            Assert.True(await seeder.SeedAsync(email, password));
            Assert.False(await seeder.SeedAsync(email, replacementPassword));
        }

        await using var verifyScope = _fixture.Services.CreateAsyncScope();
        var userManager = verifyScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);

        Assert.NotNull(user);
        Assert.True(user.IsActive);
        Assert.True(await userManager.CheckPasswordAsync(user, password));
        Assert.False(await userManager.CheckPasswordAsync(user, replacementPassword));
        Assert.Equal(new[] { UserRoles.Admin }, await userManager.GetRolesAsync(user));
    }
}
