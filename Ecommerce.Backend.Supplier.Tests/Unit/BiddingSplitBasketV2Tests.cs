using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingSplitBasketV2Tests
{
    [Fact]
    public void PreservesAllInt64Identifiers()
    {
        var line = new BiddingSplitBasketAllocation(long.MaxValue, long.MaxValue, long.MaxValue, 1, [], "Synthetic", 1, "Item", 1, 1, 1, 1, 1, 1);
        var option = new BiddingSplitBasketRecommendation(BiddingSplitBasketType.LowestCost, true, BiddingSplitBasketStatus.Optimal, true, 1, 1, 1, 100, null, null, [line], []);
        var search = new BiddingSplitBasketSearch(true, false, false, 1, 1, 1, BiddingSplitBasketStatus.Optimal, BiddingSplitBasketStatus.Optimal, BiddingSplitBasketStatus.Optimal);
        var source = new BiddingSplitBasketResponse(long.MaxValue, BiddingRequestStatus.Closed, DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow, [], "algorithm", "scoring", new(60,25,15), 1, long.MaxValue,
            [long.MaxValue], option, null, null, null, search, "Synthetic", []);
        var result = BiddingSplitBasketV2.From(source);
        const string max = "9223372036854775807";
        Assert.Equal(max, result.BiddingRequestId);
        Assert.Equal(max, result.EligibleCandidateCount);
        Assert.Equal(max, Assert.Single(result.MissingEligibleRequestItemIds));
        var mapped = Assert.Single(result.LowestCostRecommendation!.SelectedAllocations);
        Assert.Equal(max, mapped.BiddingRequestItemId);
        Assert.Equal(max, mapped.SupplierBidId);
        Assert.Equal(max, mapped.SupplierBidItemId);
    }
}
