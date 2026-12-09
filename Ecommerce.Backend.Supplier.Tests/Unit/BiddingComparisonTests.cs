using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingComparisonTests
{
    [Fact]
    public void CoverageCountsOnlyDistinctValidRequestItems()
    {
        var quote = Quote(Offer(11), Offer(11), Offer(99));
        var comparison = BiddingRequestService.ToComparisonQuotation(quote, [11, 12, 13]);
        Assert.Equal(1, comparison.CoveredItemCount);
        Assert.Equal(33.33m, comparison.BasketCoveragePercentage);
        Assert.Equal(new long[] { 12, 13 }, comparison.UncoveredRequestItemIds);
        Assert.False(comparison.CoversCompleteBasket);
        Assert.DoesNotContain(comparison.Items, item => item.BiddingRequestItemId == 99);
        Assert.Equal(quote.TotalAmount, comparison.TotalAmount);
    }

    [Fact]
    public void CompleteAndEmptyBasketsHaveDifferentCoverage()
    {
        var complete = BiddingRequestService.ToComparisonQuotation(Quote(Offer(11), Offer(12)), [11, 12]);
        Assert.Equal(100m, complete.BasketCoveragePercentage);
        Assert.True(complete.CoversCompleteBasket);
        var empty = BiddingRequestService.ToComparisonQuotation(Quote(), []);
        Assert.Equal(0m, empty.BasketCoveragePercentage);
        Assert.False(empty.CoversCompleteBasket);
    }

    private static ComparisonQuotationRow Quote(params BiddingComparisonOffer[] items) =>
        new(1, 2, "Test business", 1, 50m, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, items);

    private static BiddingComparisonOffer Offer(long itemId) =>
        new(itemId, 1, "Test product", 2, 25m, 50m, 12, 4, null, null);
}
