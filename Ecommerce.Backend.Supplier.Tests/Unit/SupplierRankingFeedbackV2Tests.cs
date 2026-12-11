using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierRankingFeedbackV2Tests
{
    [Fact]
    public void PreservesAllLongIdentifiersAsDecimalStrings()
    {
        var feedback = new SupplierRankingFeedback(false, "Synthetic", null);
        var source = new SupplierRankingFeedbackResponse(long.MaxValue, long.MaxValue, 1,
            BiddingRequestStatus.Open, SupplierBidStatus.Active, "Synthetic", new(1, 1, 1), 10, 100,
            false, "Synthetic", [new(long.MaxValue, 1, "Fixture", 1, 10, 10, 1, 1, feedback)],
            feedback, [], "Synthetic");
        var result = SupplierRankingFeedbackResponseV2.From(source);
        Assert.Equal("9223372036854775807", result.SupplierBidId);
        Assert.Equal("9223372036854775807", result.BiddingRequestId);
        Assert.Equal("9223372036854775807", Assert.Single(result.ItemFeedback).BiddingRequestItemId);
    }
}
