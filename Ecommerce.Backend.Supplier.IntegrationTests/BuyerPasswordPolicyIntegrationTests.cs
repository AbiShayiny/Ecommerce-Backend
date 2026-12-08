using System.Net;
using System.Net.Http.Json;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BuyerPasswordPolicyIntegrationTests(SupplierIntegrationFixture fixture) : IClassFixture<SupplierIntegrationFixture>
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(8, true)]
    [InlineData(15, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public async Task RegistrationEnforcesPasswordBoundaries(int length, bool accepted)
    {
        await fixture.CreateUserAsync(Ecommerce_Backend.Domain.Constants.UserRoles.Buyer);
        var password = new string('x', length);
        var email = $"buyer-boundary-{Guid.NewGuid():N}@example.test";
        using var response = await fixture.Client.PostAsJsonAsync("/api/auth/register/buyer", new
        {
            FullName = "Synthetic Buyer", Email = email, MobileNumber = "0770000000", Password = password,
            ConfirmPassword = password, Address = "Synthetic Address", District = "Colombo"
        });
        Assert.Equal(accepted ? HttpStatusCode.Created : HttpStatusCode.BadRequest, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        if (accepted) { Assert.NotNull(user); Assert.True(await users.CheckPasswordAsync(user, password)); }
        else Assert.Null(user);
    }
}
