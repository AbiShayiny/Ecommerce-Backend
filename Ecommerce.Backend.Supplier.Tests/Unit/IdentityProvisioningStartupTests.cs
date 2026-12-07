using Ecommerce_Backend;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class IdentityProvisioningStartupTests
{
    [Fact]
    public async Task ProvisioningHostValidatesAndResolvesJwtSessionDependencies()
    {
        await AssertJwtSessionDependenciesResolveAsync(seedRoles: true);
    }

    [Fact]
    public async Task NormalHostValidatesAndResolvesJwtSessionDependencies()
    {
        await AssertJwtSessionDependenciesResolveAsync(seedRoles: false);
    }

    private static async Task AssertJwtSessionDependenciesResolveAsync(bool seedRoles)
    {
        var signingKey = Convert.ToBase64String(Enumerable.Range(0, 64)
            .Select(value => (byte)value)
            .ToArray());
        var args = new[]
        {
            "--environment=Development",
            "--ConnectionStrings:EcommerceDatabase=Server=(localdb)\\MSSQLLocalDB;Database=IdentityProvisioningValidationOnly;Trusted_Connection=True;TrustServerCertificate=True",
            "--Jwt:Issuer=identity-provisioning-validation",
            "--Jwt:Audience=identity-provisioning-validation",
            $"--Jwt:SigningKey={signingKey}"
        };

        await using var app = Program.BuildApplication(args, seedRoles);
        await using var scope = app.Services.CreateAsyncScope();

        Assert.IsType<AuthSessionService>(
            scope.ServiceProvider.GetRequiredService<IAuthSessionService>());
        Assert.IsType<JwtAccountStateEvents>(
            scope.ServiceProvider.GetRequiredService<JwtAccountStateEvents>());
    }
}
