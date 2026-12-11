using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;
using static Ecommerce_Backend.Application.DTOs.Bidding.BiddingAwardEligibilityReason;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingAwardEligibilityTests
{
    private static readonly Dictionary<long, BiddingComparisonRequirement> Requirements = new()
    {
        [1] = new(1, "First keyboard", 7, 2, "USB", null),
        [2] = new(2, "Second keyboard", 7, 2, "USB", null)
    };

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(59, true)]
    [InlineData(60, false)]
    public void AwardWindowIncludesClosingButExcludesAwardDeadline(int minutesAfterClosing, bool expected)
    {
        var end = DateTimeOffset.UnixEpoch.AddHours(1);
        var request = new BiddingRequest(1, DateTimeOffset.UnixEpoch);
        request.Publish(1, 60, DateTimeOffset.UnixEpoch, end, DateTimeOffset.UnixEpoch);
        Assert.Equal(expected, BiddingAwardEligibility.IsWindowOpen(request, end.AddHours(1), end.AddMinutes(minutesAfterClosing)));
        Assert.False(BiddingAwardEligibility.IsWindowOpen(request, null, end));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, false)]
    [InlineData(2, 2, false)]
    [InlineData(3, 2, false)]
    [InlineData(4, 2, true)]
    public void SharedProductRequiresEnoughStockForTheWholeBasket(int stock, int eligibleLines, bool complete)
    {
        var result = Evaluate(Line(1) with { AvailableStock = stock }, Line(2) with { AvailableStock = stock });
        Assert.True(result.CoversCompleteBasket);
        Assert.Equal(eligibleLines, result.EligibleCoveredItemCount);
        Assert.Equal(complete, result.IsWholeQuotationStockFeasible);
        Assert.Equal(complete, result.IsCompleteBasketEligible);
        Assert.Equal(stock is 2 or 3, result.ReasonCodes.Contains(AggregateStockInsufficient));
    }

    [Fact]
    public void PartialQuotePreservesEligibleLinesAndRejectsSplitQuantityAndWrongOwner()
    {
        var partial = Evaluate(Line(1));
        Assert.True(Assert.Single(partial.Items).IsEligible);
        Assert.True(partial.IsWholeQuotationStockFeasible);
        Assert.False(partial.IsCompleteBasketEligible);
        Assert.Equal(50m, partial.EligibleBasketCoveragePercentage);

        var invalid = Evaluate(Line(1) with { Quantity = 1, LineTotal = 0 },
            Line(2) with { ProductOwnerId = 81, ProductName = "Private listing" });
        Assert.DoesNotContain(invalid.Items, item => item.IsEligible);
        Assert.Contains(InvalidQuotationItem, invalid.Items[0].ReasonCodes);
        Assert.Contains(InvalidNegotiatedPrice, invalid.Items[0].ReasonCodes);
        Assert.Contains(ProductOwnershipMismatch, invalid.Items[1].ReasonCodes);
        Assert.Null(invalid.Items[1].ProductName);
    }

    private static BiddingAwardEligibleQuotation Evaluate(params AwardQuotationLineRow[] lines) =>
        BiddingAwardEligibility.Evaluate(new(1, 11, "Supplier", true, 1, [1], lines.Sum(item => item.LineTotal), lines),
            Requirements);

    private static AwardQuotationLineRow Line(long item) =>
        new(item, item, 100, 2, 10m, 20m, 12, 5, 11, "Keyboard", 7, 4, true);
}
