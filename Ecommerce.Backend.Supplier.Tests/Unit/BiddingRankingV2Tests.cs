using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingRankingV2Tests
{
    [Fact]
    public void MapsEveryRankingIdentifierWithoutLosingPrecision()
    {
        var factors = new BiddingRankingFactors(1, 1, 1);
        var offer = new BiddingRankedQuotation(1, long.MaxValue, "Synthetic", 1, 1, "Fixture", 1, 1, 1, 1, 100, factors, 1);
        var source = new BiddingRankingResponse(long.MaxValue, BiddingRequestStatus.Open, factors, "Synthetic", 1, 25,
            new("p", "w", "d", "b", "t", "e"), [new(long.MaxValue, "Fixture", 1, 1, [offer])], 1, [offer]);
        var result = BiddingRankingResponseV2.From(source);
        Assert.Equal("9223372036854775807", result.BiddingRequestId);
        Assert.Equal("9223372036854775807", Assert.Single(result.ItemRankings).BiddingRequestItemId);
        Assert.Equal("9223372036854775807", Assert.Single(result.ItemRankings[0].Offers).SupplierBidId);
        Assert.Equal("9223372036854775807", Assert.Single(result.CompleteBasketRankings).SupplierBidId);
    }
}
