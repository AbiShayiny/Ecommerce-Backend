using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingQuotationRankingTests
{
    [Theory]
    [InlineData(60, 25, 15, 1, 80, 70)]
    [InlineData(100, 0, 0, 1, 100, 50)]
    [InlineData(0, 10, 0, 2, 50, 100)]
    [InlineData(0, 0, 1, 2, 50, 100)]
    public void WeightsSelectTheBestTradeOff(int price, int warranty, int delivery, long winner,
        int firstScore, int secondScore)
    {
        var result = Rank(new() { PriceWeight = price, WarrantyWeight = warranty, DeliveryWeight = delivery },
            Quote(1, Offer(1, 20, 12, 4)), Quote(2, Offer(1, 40, 24, 2)));

        var ranked = Assert.Single(result.ItemRankings).Offers;
        Assert.Equal(winner, ranked[0].SupplierBidId);
        Assert.Equal((decimal)firstScore, ranked.Single(offer => offer.SupplierBidId == 1).WeightedScore);
        Assert.Equal((decimal)secondScore, ranked.Single(offer => offer.SupplierBidId == 2).WeightedScore);
        Assert.Equal(100m, result.EffectiveWeights.Price + result.EffectiveWeights.Warranty + result.EffectiveWeights.Delivery);
        Assert.All(ranked, offer =>
        {
            Assert.InRange(offer.WeightedScore, 0, 100);
            Assert.InRange(offer.CriterionScores.Price, 0, 100);
            Assert.InRange(offer.CriterionScores.Warranty, 0, 100);
            Assert.InRange(offer.CriterionScores.Delivery, 0, 100);
        });
    }

    [Fact]
    public void EqualScoresUseCompetitionRanksAndStableQuotationIds()
    {
        var quotes = new[] { Quote(9, Offer(1, 25, 0, 1)), Quote(4, Offer(1, 20, 0, 1)),
            Quote(3, Offer(1, 20, 0, 1)), Quote(1, Offer(1, 20, 12, 0)) };
        var full = Assert.Single(Rank(new(), quotes).ItemRankings);
        var limited = Assert.Single(Rank(new() { ResultLimit = 1 }, quotes).ItemRankings);
        Assert.Equal(new long[] { 3, 4, 9 }, full.Offers.Select(offer => offer.SupplierBidId));
        Assert.Equal(new[] { 1, 1, 3 }, full.Offers.Select(offer => offer.Rank));
        Assert.Equal(new BiddingRankingFactors(100, 100, 100), full.Offers[0].CriterionScores);
        Assert.Equal(full.Offers[0], Assert.Single(limited.Offers));
        Assert.Equal(3, limited.EligibleOfferCount);
    }

    [Fact]
    public void PartialOrInvalidQuantityCannotInfluenceCompleteBasketNormalization()
    {
        var result = Rank(new() { PriceWeight = 1, WarrantyWeight = 1, DeliveryWeight = 1 },
            Quote(1, Offer(1, 20, 12, 2), Offer(2, 30, 24, 5)),
            Quote(2, Offer(1, 10, 48, 1), Offer(2, 1, 120, 1) with { Quantity = 1 }),
            Quote(3, Offer(1, 25, 24, 7), Offer(2, 30, 24, 3)));

        Assert.Equal(new BiddingRankingFactors(33.333334m, 33.333333m, 33.333333m), result.EffectiveWeights);
        Assert.Equal(2, result.ItemRankings.Count);
        Assert.Equal(2, result.ItemRankings[0].Offers[0].SupplierBidId);
        Assert.Equal(50m, result.ItemRankings[0].Offers[0].BasketCoveragePercentage);
        Assert.Equal(2, result.ItemRankings[1].EligibleOfferCount);
        Assert.Equal(2, result.CompleteBasketQuotationCount);
        var basket = result.CompleteBasketRankings.Single(row => row.SupplierBidId == 1);
        Assert.Equal(100m, basket.NegotiatedTotal);
        Assert.Equal(18m, basket.WarrantyMonths);
        Assert.Equal(5, basket.DeliveryDays);
        Assert.Equal(new BiddingRankingFactors(100m, 75m, 100m), basket.CriterionScores);
        Assert.Equal(91.666667m, basket.WeightedScore);
    }

    [Fact]
    public void SupplierFeedbackTakesTheWholeCohortEvenWhenCallerFallsOutsideBuyerResultLimit()
    {
        var quotes = Enumerable.Range(1, 29).Select(id => Quote(id, Offer(1, id, 12, 4)))
            .Append(Quote(0, Offer(1, 100, 12, 4))).ToArray();
        var buyer = Rank(new(), quotes);
        Assert.Equal(25, Assert.Single(buyer.ItemRankings).Offers.Count);
        Assert.DoesNotContain(buyer.CompleteBasketRankings, quote => quote.SupplierBidId == 0);

        var feedback = Feedback(quotes);
        Assert.Equal(new SupplierRankingPerformance("lower-third", "25+", "lower-third", "upper-third", "upper-third"),
            feedback.CompleteBasketFeedback!.Performance);
        Assert.Equal(feedback.CompleteBasketFeedback, Assert.Single(feedback.ItemFeedback).Feedback);
    }

    [Fact]
    public void SupplierFeedbackRetainsCompetitionTiesAndSuppressesSmallCohorts()
    {
        var quotes = new[] { Quote(1, Offer(1, 10, 0, 4)), Quote(2, Offer(1, 20, 0, 4)),
            Quote(0, Offer(1, 10, 0, 4)) };
        var feedback = Feedback(quotes);
        Assert.Equal("upper-third", Assert.Single(feedback.ItemFeedback).Feedback.Performance!.RankBand);

        var suppressed = Feedback([quotes[0], quotes[2]]);
        Assert.False(suppressed.FeedbackAvailable);
        Assert.Equal("Insufficient comparison data.", suppressed.Message);
        Assert.Null(suppressed.CompleteBasketFeedback!.Performance);
        Assert.Null(Assert.Single(suppressed.ItemFeedback).Feedback.Performance);
        Assert.Empty(suppressed.ImprovementSuggestions);
    }

    private static SupplierRankingFeedbackResponse Feedback(ComparisonQuotationRow[] quotes)
    {
        var ranking = new BiddingQuotationRanking([new(1, "Keyboard", 1, 2, "USB", null)], new(), feedbackBidId: 0);
        foreach (var quote in quotes)
            ranking.Observe(quote);
        if (ranking.PrepareFeedback())
        {
            foreach (var quote in quotes)
                ranking.CompareForFeedback(quote);
        }
        return ranking.ToSupplierFeedback(new SupplierBid(1, 1, DateTimeOffset.UnixEpoch));
    }

    private static BiddingRankingResponse Rank(BiddingRankingQuery query, params ComparisonQuotationRow[] quotes)
    {
        BiddingComparisonRequirement[] requirements = quotes.Any(quote => quote.Items.Any(item => item.BiddingRequestItemId == 2))
            ? [new(1, "Keyboard", 1, 2, "USB", null), new(2, "Mouse", 1, 2, "USB", null)]
            : [new(1, "Keyboard", 1, 2, "USB", null)];
        var ranking = new BiddingQuotationRanking(requirements, query);
        foreach (var quote in quotes)
            ranking.Observe(quote);
        foreach (var quote in quotes)
            ranking.Score(quote);
        return ranking.ToResponse(1, BiddingRequestStatus.Open);
    }

    private static ComparisonQuotationRow Quote(long id, params BiddingComparisonOffer[] items) =>
        new(id, 1, "Test business", 1, items.Sum(item => item.LineTotal), null,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, items);

    private static BiddingComparisonOffer Offer(long item, decimal unitPrice, int warranty, int days) =>
        new(item, 1, "Test product", 2, unitPrice, unitPrice * 2, warranty, days, null, null);
}
