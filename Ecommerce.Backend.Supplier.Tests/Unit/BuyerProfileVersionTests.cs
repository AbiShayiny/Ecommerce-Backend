using Ecommerce_Backend.Application.DTOs.Buyer;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BuyerProfileVersionTests
{
    [Fact]
    public void VersionIsStableAndChangesWhenAnyProfileValueChanges()
    {
        var profile = new BuyerProfileResponse("Synthetic", "buyer@example.invalid", "123", "Street", "District");
        var version = BuyerProfileVersion.Calculate(profile);
        Assert.Equal(32, version.Length);
        Assert.Equal(version, BuyerProfileVersion.Calculate(profile));
        Assert.NotEqual(version, BuyerProfileVersion.Calculate(profile with { Address = "Changed" }));
        Assert.NotEqual(version, BuyerProfileVersion.Calculate(profile with { Email = "other@example.invalid" }));
    }
}
