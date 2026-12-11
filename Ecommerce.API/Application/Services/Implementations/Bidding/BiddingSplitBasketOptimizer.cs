using Ecommerce_Backend.Application.DTOs.Bidding;
using static Ecommerce_Backend.Application.DTOs.Bidding.BiddingSplitBasketType;

namespace Ecommerce_Backend.Application.Services.Implementations.Bidding;

internal sealed class BiddingSplitBasketOptimizer(int maxAttempts = BiddingSplitBasketOptimizer.DefaultMaxAttempts)
{
    internal const string Algorithm = "bounded-branch-and-bound-v1";
    internal const int DefaultMaxAttempts = 100_000;

    public SplitBasketOptimization Optimize(BiddingSplitBasketCandidates snapshot, int itemCount,
        BiddingRankingPreferences preferences, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var missing = snapshot.MissingItemIds;
        var single = snapshot.ScoreSingleSupplier(preferences) is { } singleLines ? Solution.From(singleLines) : null;
        var lowest = new SearchResult(null, false);
        var bestValue = lowest;
        var multi = lowest;
        var fullCoveragePossible = itemCount > 0 && missing.Length == 0;
        if (fullCoveragePossible)
        {
            var candidates = snapshot.ScoreRetained(preferences);
            var cohorts = candidates.GroupBy(candidate => candidate.Allocation.BiddingRequestItemId)
                .OrderBy(group => group.Key).Select((group, slot) => new Cohort(slot, group.ToArray()))
                .OrderBy(cohort => cohort.Lines.Length).ThenBy(cohort => cohort.Slot).ToArray();
            lowest = Search(cohorts, itemCount, LowestCost, single, cancellationToken);
            bestValue = Search(cohorts, itemCount, BestValue, lowest.Best, cancellationToken);
            var splitSeed = lowest.Best is { SupplierCount: > 1 } ? lowest.Best : null;
            multi = Search(cohorts, itemCount, MultiSupplier, splitSeed, cancellationToken);
        }

        var candidateLimit = fullCoveragePossible && snapshot.LimitReached;
        var lowestStatus = Status(lowest, candidateLimit);
        var valueStatus = Status(bestValue, candidateLimit);
        var multiStatus = Status(multi, candidateLimit);
        var searchLimit = lowest.Exhausted || bestValue.Exhausted || multi.Exhausted;
        var search = new BiddingSplitBasketSearch(!searchLimit && !candidateLimit, snapshot.LimitReached, searchLimit,
            snapshot.Limit, maxAttempts, snapshot.RetainedCount, lowestStatus, valueStatus, multiStatus);
        var explanation = Explain(snapshot, missing, lowestStatus);
        return new(missing, ToRecommendation(lowest.Best, LowestCost, lowestStatus, single?.Total),
            ToRecommendation(bestValue.Best, BestValue, valueStatus, single?.Total),
            ToRecommendation(single, SingleSupplier, BiddingSplitBasketStatus.Optimal, null),
            ToRecommendation(multi.Best, MultiSupplier, multiStatus, single?.Total), search, explanation);
    }

    private SearchResult Search(Cohort[] cohorts, int itemCount, BiddingSplitBasketType type, Solution? best,
        CancellationToken cancellationToken)
    {
        if (cohorts.Length != itemCount ||
            (type == MultiSupplier && cohorts.SelectMany(cohort => cohort.Lines).Select(line => line.SupplierId)
                .Distinct().Take(2).Count() < 2))
            return new(best, false);

        var byValue = type == BestValue;
        var choices = new SplitBasketCandidate[cohorts.Length][];
        var cheapestRemaining = new decimal[cohorts.Length + 1];
        var bestRemainingScore = new decimal[cohorts.Length + 1];
        for (var depth = cohorts.Length - 1; depth >= 0; depth--)
        {
            var lines = cohorts[depth].Lines;
            var ordered = byValue
                ? lines.OrderByDescending(line => line.Score).ThenBy(line => line.Cost)
                : lines.OrderBy(line => line.Cost);
            choices[depth] = ordered.ThenBy(line => line.Allocation.SupplierBidId)
                .ThenBy(line => line.Allocation.SupplierBidItemId).ToArray();
            cheapestRemaining[depth] = cheapestRemaining[depth + 1] + lines.Min(line => line.Cost);
            bestRemainingScore[depth] = bestRemainingScore[depth + 1] + lines.Max(line => line.Score);
        }

        var path = new SplitBasketCandidate[cohorts.Length];
        var stockUsed = new Dictionary<int, int>();
        var attempts = 0;
        var finished = Visit(0, 0, 0);
        return new(best, !finished);

        bool Visit(int depth, decimal total, decimal score)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (best is { } incumbent)
            {
                var maximumScore = score + bestRemainingScore[depth];
                var costIsWorse = total + cheapestRemaining[depth] > incumbent.Total;
                if (byValue ? maximumScore < incumbent.Score || (maximumScore == incumbent.Score && costIsWorse) : costIsWorse)
                    return true;
            }

            if (depth == path.Length)
            {
                var suppliers = path.Select(line => line.SupplierId).Distinct().Count();
                if ((type != MultiSupplier || suppliers > 1) && IsBetter(best, path, total, score, suppliers, byValue))
                    best = new((SplitBasketCandidate[])path.Clone(), total, score, suppliers);
                return true;
            }

            foreach (var line in choices[depth])
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (attempts == maxAttempts)
                    return false;
                attempts++;
                var offer = line.Allocation;
                var used = stockUsed.GetValueOrDefault(offer.OfferedProductId);
                if (offer.Quantity > line.AvailableStock - used)
                    continue;

                stockUsed[offer.OfferedProductId] = used + offer.Quantity;
                path[cohorts[depth].Slot] = line;
                var complete = Visit(depth + 1, total + line.Cost, score + line.Score);
                if (used == 0)
                    stockUsed.Remove(offer.OfferedProductId);
                else
                    stockUsed[offer.OfferedProductId] = used;

                if (!complete)
                    return false;
            }
            return true;
        }
    }

    private static bool IsBetter(Solution? best, SplitBasketCandidate[] path, decimal total, decimal score,
        int suppliers, bool byValue)
    {
        if (best is null)
            return true;
        if (byValue && score != best.Score)
            return score > best.Score;
        if (total != best.Total)
            return total < best.Total;
        if (suppliers != best.SupplierCount)
            return suppliers < best.SupplierCount;

        for (var index = 0; index < path.Length; index++)
        {
            var left = path[index].Allocation;
            var right = best.Lines[index].Allocation;
            if (left.SupplierBidId != right.SupplierBidId)
                return left.SupplierBidId < right.SupplierBidId;
            if (left.SupplierBidItemId != right.SupplierBidItemId)
                return left.SupplierBidItemId < right.SupplierBidItemId;
        }
        return false;
    }

    private static BiddingSplitBasketStatus Status(SearchResult result, bool candidateLimit) =>
        (result.Best is not null, result.Exhausted || candidateLimit) switch
        {
            (true, false) => BiddingSplitBasketStatus.Optimal,
            (true, true) => BiddingSplitBasketStatus.FeasibleUnproven,
            (false, false) => BiddingSplitBasketStatus.Infeasible,
            _ => BiddingSplitBasketStatus.Undetermined
        };

    private static BiddingSplitBasketRecommendation? ToRecommendation(Solution? solution, BiddingSplitBasketType type,
        BiddingSplitBasketStatus status, decimal? comparison)
    {
        if (solution is null)
            return null;

        var byValue = type == BestValue;
        var savings = comparison is > 0 && solution.Total <= comparison ? comparison - solution.Total : null;
        var percentage = savings.HasValue ? Math.Round(savings.Value / comparison!.Value * 100m, 2) : (decimal?)null;
        var groups = solution.Lines.GroupBy(line => line.SupplierId).OrderBy(group => group.First().Allocation.SupplierBidId)
            .Select(group => new BiddingSplitBasketSupplierGroup(group.First().Allocation.SupplierBusinessName,
                group.First().Allocation.SupplierBidId, group.Sum(line => line.Cost),
                group.Select(line => line.Allocation.BiddingRequestItemId).ToArray())).ToArray();
        return new(type, true, status, status == BiddingSplitBasketStatus.Optimal, solution.Total,
            byValue ? Math.Round(solution.Score / solution.Lines.Length, 6, MidpointRounding.AwayFromZero) : null,
            solution.SupplierCount, 100m, savings, percentage,
            solution.Lines.Select(line => byValue ? line.Allocation : line.Allocation with { WeightedScore = null }).ToArray(), groups);
    }

    private static string Explain(BiddingSplitBasketCandidates snapshot, long[] missing, BiddingSplitBasketStatus lowest) =>
        !snapshot.HasActiveQuotations ? "No active quotations." :
        snapshot.EligibleCount == 0 ? "No eligible quotation lines." :
        missing.Length > 0 ? "Some requested items have no eligible offers." :
        lowest switch
        {
            BiddingSplitBasketStatus.Infeasible => "No complete allocation can satisfy aggregate inventory constraints.",
            BiddingSplitBasketStatus.Undetermined => "A computational limit was reached before complete-basket feasibility could be determined.",
            BiddingSplitBasketStatus.FeasibleUnproven => "A complete feasible allocation was found. Global optimality could not be established within the computational limits.",
            _ => "A globally optimal lowest-cost complete allocation was found."
        };

    private sealed record Cohort(int Slot, SplitBasketCandidate[] Lines);
    private sealed record SearchResult(Solution? Best, bool Exhausted);
    private sealed record Solution(SplitBasketCandidate[] Lines, decimal Total, decimal Score, int SupplierCount)
    {
        public static Solution From(SplitBasketCandidate[] lines) =>
            new(lines.OrderBy(line => line.Allocation.BiddingRequestItemId).ToArray(), lines.Sum(line => line.Cost),
                lines.Sum(line => line.Score), lines.Select(line => line.SupplierId).Distinct().Count());
    }
}

internal sealed record SplitBasketOptimization(long[] MissingItemIds, BiddingSplitBasketRecommendation? Lowest,
    BiddingSplitBasketRecommendation? BestValue, BiddingSplitBasketRecommendation? Single,
    BiddingSplitBasketRecommendation? Multi, BiddingSplitBasketSearch Search, string Explanation);
