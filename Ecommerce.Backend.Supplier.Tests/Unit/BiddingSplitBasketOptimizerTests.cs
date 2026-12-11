using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Xunit;
using static Ecommerce_Backend.Application.DTOs.Bidding.BiddingSplitBasketStatus;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingSplitBasketOptimizerTests
{
    [Fact]
    public void GreedyCombinationIsRejectedAndEqualCostTiesAreStable()
    {
        var snapshot = Candidates(2,
            Quote(1, Line(1, 10, 5, 3), Line(2, 10, 5, 3)),
            Quote(2, Line(1, 20, 9), Line(2, 21, 9)));
        var result = new BiddingSplitBasketOptimizer().Optimize(snapshot, 2, new(), default);

        Assert.Equal(14m, result.Lowest!.NegotiatedTotal);
        Assert.Equal(new long[] { 1, 2 }, result.Lowest.SelectedAllocations.Select(line => line.SupplierBidId));
        Assert.Equal(new long[] { 1, 2 }, result.Lowest.SelectedAllocations.Select(line => line.BiddingRequestItemId));
        Assert.All(result.Lowest.SelectedAllocations, line => Assert.Equal(2, line.Quantity));
        Assert.Equal(18m, result.Single!.NegotiatedTotal);
        Assert.Equal(4m, result.Multi!.SavingsAmount);
        Assert.Equal(22.22m, result.Multi.SavingsPercentage);
        Assert.True(result.Search.Complete);
    }

    [Fact]
    public void PreferencesChangeBestValueButLeaveLowestCostAndSavingsBaselineStable()
    {
        var snapshot = Candidates(2,
            Quote(1, Line(1, 10, 10), Line(2, 11, 10)),
            Quote(2, Line(1, 20, 15, warranty: 24), Line(2, 21, 15, warranty: 24)));
        var optimizer = new BiddingSplitBasketOptimizer();
        var price = optimizer.Optimize(snapshot, 2, new() { PriceWeight = 1, WarrantyWeight = 0, DeliveryWeight = 0 }, default);
        var warranty = optimizer.Optimize(snapshot, 2, new() { PriceWeight = 0, WarrantyWeight = 2, DeliveryWeight = 0 }, default);
        Assert.Equal(20m, price.BestValue!.NegotiatedTotal);
        Assert.Equal(30m, warranty.BestValue!.NegotiatedTotal);
        Assert.Equal(100m, warranty.BestValue.WeightedScore);
        Assert.Null(warranty.BestValue.SavingsAmount);
        Assert.Null(warranty.BestValue.SavingsPercentage);
        Assert.Equal(20m, warranty.Lowest!.NegotiatedTotal);
        Assert.Equal(20m, warranty.Single!.NegotiatedTotal);
        Assert.Equal(25m, warranty.Multi!.NegotiatedTotal);
        Assert.Null(warranty.Multi.SavingsAmount);
        Assert.All(price.BestValue.SelectedAllocations, line => Assert.Equal(100m, line.WeightedScore));
    }

    [Fact]
    public void PartialQuotesCanFormACompleteBasketAndAllZeroWarrantiesScoreOneHundred()
    {
        var snapshot = Candidates(2, Quote(1, Line(1, 10, 5)), Quote(2, Line(2, 20, 7)));
        var result = new BiddingSplitBasketOptimizer().Optimize(snapshot, 2,
            new() { PriceWeight = 0, WarrantyWeight = 100, DeliveryWeight = 0 }, default);
        Assert.Null(result.Single);
        Assert.Equal(12m, result.Lowest!.NegotiatedTotal);
        Assert.Equal(2, result.Multi!.DistinctSupplierCount);
        Assert.Null(result.Multi.SavingsAmount);
        Assert.Equal(100m, result.BestValue!.WeightedScore);
    }

    [Fact]
    public void ProvenInventoryInfeasibilityAndMissingCoverageAreDistinct()
    {
        var optimizer = new BiddingSplitBasketOptimizer();
        var sameProduct = Candidates(2, Quote(1, Line(1, 10, 5, 2), Line(2, 10, 5, 2)));
        var infeasible = optimizer.Optimize(sameProduct, 2, new(), default);
        Assert.Null(infeasible.Lowest);
        Assert.Empty(infeasible.MissingItemIds);
        Assert.Equal(Infeasible, infeasible.Search.LowestCostStatus);
        Assert.Contains("inventory", infeasible.Explanation);
        var missing = optimizer.Optimize(Candidates(2, Quote(1, Line(1, 10, 5))), 2, new(), default);
        Assert.Equal(2L, Assert.Single(missing.MissingItemIds));
        Assert.Contains("no eligible offers", missing.Explanation);
    }

    [Fact]
    public void WorkLimitDistinguishesFeasibleResultsFromUnknownFeasibility()
    {
        var snapshot = Candidates(2,
            Quote(1, Line(1, 10, 5)), Quote(2, Line(2, 20, 5)), Quote(3, Line(2, 30, 6)));
        var beforeFirst = new BiddingSplitBasketOptimizer(1).Optimize(snapshot, 2, new(), default);
        Assert.True(beforeFirst.Search.SearchLimitReached);
        Assert.Equal(Undetermined, beforeFirst.Search.LowestCostStatus);
        Assert.Null(beforeFirst.Lowest);

        var afterFirst = new BiddingSplitBasketOptimizer(2).Optimize(snapshot, 2, new(), default);
        Assert.Equal(FeasibleUnproven, afterFirst.Search.LowestCostStatus);
        Assert.False(afterFirst.Lowest!.OptimalityProven);
        Assert.True(afterFirst.Lowest.CompleteBasket);
        Assert.Equal(10m, afterFirst.Lowest.NegotiatedTotal);
    }

    [Fact]
    public void BestValueRetainsKnownFeasibleBasketWhenItsPreferredBranchExhaustsTheBudget()
    {
        var snapshot = Candidates(2,
            Quote(1, Line(1, 10, 3, 2, 24), Line(2, 10, 2, 2, 24)),
            Quote(2, Line(1, 20, 2)), Quote(3, Line(2, 30, 4)));
        var result = new BiddingSplitBasketOptimizer(2).Optimize(snapshot, 2,
            new() { PriceWeight = 0, WarrantyWeight = 100, DeliveryWeight = 0 }, default);
        Assert.Equal(4m, result.Lowest!.NegotiatedTotal);
        Assert.Equal(4m, result.BestValue!.NegotiatedTotal);
        Assert.Equal(FeasibleUnproven, result.BestValue.OptimizationStatus);
    }

    [Fact]
    public void CandidateLimitPreservesFullCountsScoringBaselinesAndExactSingleSupplierComparison()
    {
        var requirements = Requirements(2);
        var snapshot = new BiddingSplitBasketCandidates(requirements.Values.ToArray(), limit: 1);
        foreach (var quote in new[] { Quote(1, Line(1, 10, 8)), Quote(2, Line(2, 20, 8)),
            Quote(3, Line(1, 30, 10), Line(2, 31, 10)), Quote(4, Line(1, 40, 4)) })
            snapshot.Observe(quote, BiddingAwardEligibility.Evaluate(quote, requirements));

        var result = new BiddingSplitBasketOptimizer().Optimize(snapshot, 2,
            new() { PriceWeight = 100, WarrantyWeight = 0, DeliveryWeight = 0 }, default);
        Assert.Equal(5, snapshot.EligibleCount);
        Assert.Equal(1, result.Search.RetainedCandidateCount);
        Assert.True(result.Search.CandidateLimitReached);
        Assert.Empty(result.MissingItemIds);
        Assert.Equal(FeasibleUnproven, result.Search.LowestCostStatus);
        Assert.Equal(Undetermined, result.Search.MultiSupplierStatus);
        Assert.True(result.Single!.OptimalityProven);
        Assert.Equal(20m, result.Lowest!.NegotiatedTotal);
        Assert.Equal(60m, result.BestValue!.WeightedScore);
    }

    [Fact]
    public void HonorsCancellation()
    {
        Assert.Throws<OperationCanceledException>(() =>
            new BiddingSplitBasketOptimizer().Optimize(Candidates(1), 1, new(), new CancellationToken(true)));
    }

    [Fact]
    public void SmallGeneratedBasketsMatchExhaustiveEnumeration()
    {
        var random = new Random(24);
        for (var sample = 0; sample < 50; sample++)
        {
            var quotes = Enumerable.Range(1, 3).Select(bid =>
            {
                var stock = random.Next(2, 7);
                return Quote(bid, Enumerable.Range(1, 3).Select(item =>
                    Line(item, bid * 10 + random.Next(2), random.Next(1, 9), stock, random.Next(0, 25))).ToArray());
            }).ToArray();
            var snapshot = Candidates(3, quotes);
            var preferences = new BiddingRankingPreferences();
            var cohorts = snapshot.ScoreRetained(preferences).GroupBy(line => line.Allocation.BiddingRequestItemId).ToArray();
            var feasible = (from first in cohorts[0]
                            from second in cohorts[1]
                            from third in cohorts[2]
                            let lines = new[] { first, second, third }
                            where lines.GroupBy(line => line.Allocation.OfferedProductId).All(productLines =>
                                productLines.Sum(line => line.Allocation.Quantity) <= productLines.First().AvailableStock)
                            select new
                            {
                                Cost = lines.Sum(line => line.Cost),
                                Score = lines.Sum(line => line.Score),
                                Suppliers = lines.Select(line => line.SupplierId).Distinct().Count(),
                                Ids = lines.Select(line => (long)line.SupplierId).ToArray()
                            }).ToArray();
            var result = new BiddingSplitBasketOptimizer().Optimize(snapshot, 3, preferences, default);
            var cheapest = feasible.OrderBy(row => row.Cost).ThenBy(row => row.Suppliers)
                .ThenBy(row => row.Ids[0]).ThenBy(row => row.Ids[1]).ThenBy(row => row.Ids[2]).First();
            var best = feasible.OrderByDescending(row => row.Score).ThenBy(row => row.Cost).ThenBy(row => row.Suppliers)
                .ThenBy(row => row.Ids[0]).ThenBy(row => row.Ids[1]).ThenBy(row => row.Ids[2]).First();
            Assert.True(result.Search.Complete);
            Assert.Equal(cheapest.Ids, result.Lowest!.SelectedAllocations.Select(line => line.SupplierBidId));
            Assert.Equal(best.Ids, result.BestValue!.SelectedAllocations.Select(line => line.SupplierBidId));
            Assert.Equal(feasible.Where(row => row.Suppliers > 1).Min(row => row.Cost), result.Multi!.NegotiatedTotal);
        }
    }

    private static BiddingSplitBasketCandidates Candidates(int itemCount, params AwardQuotationRow[] quotes)
    {
        var requirements = Requirements(itemCount);
        var snapshot = new BiddingSplitBasketCandidates(requirements.Values.ToArray());
        foreach (var quote in quotes)
            snapshot.Observe(quote, BiddingAwardEligibility.Evaluate(quote, requirements));
        return snapshot;
    }

    private static Dictionary<long, BiddingComparisonRequirement> Requirements(int count) =>
        Enumerable.Range(1, count).ToDictionary(id => (long)id, id => new BiddingComparisonRequirement(id, "Item", 7, 2, "", null));

    private static AwardQuotationRow Quote(int id, params AwardQuotationLineRow[] items) =>
        new(id, id, $"Supplier {id}", true, 1, [1], items.Sum(line => line.LineTotal),
            items.Select(line => line with { Id = id * 10 + line.Id, ProductOwnerId = id }).ToArray());

    private static AwardQuotationLineRow Line(long item, int product, decimal price, int stock = 4, int warranty = 0) =>
        new(item, item, product, 2, price / 2, price, warranty, 5, null, "Keyboard", 7, stock, true);
}
