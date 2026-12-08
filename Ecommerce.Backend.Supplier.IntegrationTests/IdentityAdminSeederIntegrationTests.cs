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

    [Theory]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(15, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public async Task ProvisioningEnforcesPasswordBoundaries(int length, bool accepted)
    {
        var email = $"boundary-{Guid.NewGuid():N}@example.test";
        var password = new string('x', length);
        await using var scope = _fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var seeder = new IdentityAdminSeeder(services.GetRequiredService<ApplicationDbContext>(),
            services.GetRequiredService<UserManager<ApplicationUser>>(), services.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        if (accepted)
        {
            Assert.True(await seeder.SeedAsync(email, password));
            var users = services.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.True(await users.CheckPasswordAsync(user, password));
        }
        else
            await Assert.ThrowsAsync<ArgumentException>(() => seeder.SeedAsync(email, password));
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
