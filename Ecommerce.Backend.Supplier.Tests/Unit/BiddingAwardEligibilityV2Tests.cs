using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingAwardEligibilityV2Tests
{
    [Fact]
    public void ConvertsAllIdentifierFieldsWithoutPrecisionLoss()
    {
        var item = new BiddingAwardEligibleItem(long.MaxValue, long.MaxValue, 1, "synthetic", 1, 1, 1, 1, 1, 1, true, []);
        var quote = new BiddingAwardEligibleQuotation(long.MaxValue, "synthetic", 1, [], 1, 1, 1, 1, 100, 100, true, true, true, [item], []);
        var source = new BiddingAwardEligibilityResponse(long.MaxValue, BiddingRequestStatus.Closed, DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, long.MaxValue, [], [], 1, 1, 1, [long.MaxValue], 1, 25, [quote], null);
        var result = BiddingAwardEligibilityV2.From(source);
        const string max = "9223372036854775807";
        Assert.Equal(max, result.BiddingRequestId);
        Assert.Equal(max, Assert.Single(result.MissingEligibleRequestItemIds));
        Assert.Equal(max, Assert.Single(result.Quotations).SupplierBidId);
        Assert.Equal(max, Assert.Single(result.Quotations[0].Items).BiddingRequestItemId);
        Assert.Equal(max, result.Quotations[0].Items[0].SupplierBidItemId);
    }
}
