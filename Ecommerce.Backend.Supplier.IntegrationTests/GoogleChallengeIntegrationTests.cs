using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class GoogleChallengeIntegrationTests(SupplierIntegrationFixture fixture) : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task BrowserBindingExpiryAndSingleUseAreEnforcedWithoutGoogleProvider()
    {
        await using var scope=fixture.Services.CreateAsyncScope();
        var service=scope.ServiceProvider.GetRequiredService<IGoogleChallengeService>();
        var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var first=await service.CreateAsync();
        var other=await service.CreateAsync();
        Assert.False(await service.TryConsumeAsync(first.Nonce,other.BrowserBindingValue));
        Assert.False(await service.TryConsumeAsync("invalid",first.BrowserBindingValue));
        Assert.True(await service.TryConsumeAsync(first.Nonce,first.BrowserBindingValue));
        Assert.False(await service.TryConsumeAsync(first.Nonce,first.BrowserBindingValue));
        var hash=SHA256.HashData(WebEncoders.Base64UrlDecode(other.Nonce));
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.GoogleSignInChallenges SET ExpiresAtUtc = DATEADD(second,-1,SYSUTCDATETIME()) WHERE NonceHash = {hash}");
        Assert.False(await service.TryConsumeAsync(other.Nonce,other.BrowserBindingValue));
    }
}
