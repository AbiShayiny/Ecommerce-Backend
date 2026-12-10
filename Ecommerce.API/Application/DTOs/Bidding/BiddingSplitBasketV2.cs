using System.Globalization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingSplitAllocationV2(string BiddingRequestItemId, string SupplierBidId,
    string SupplierBidItemId, string SupplierBusinessName, string ProductName, int Quantity,
    decimal NegotiatedUnitPrice, decimal NegotiatedLineTotal, decimal? WeightedScore);
public sealed record BiddingSplitOptionV2(BiddingSplitBasketType RecommendationType, bool CompleteBasket,
    BiddingSplitBasketStatus OptimizationStatus, bool OptimalityProven, decimal NegotiatedTotal,
    decimal? WeightedScore, int DistinctSupplierCount, IReadOnlyList<BiddingSplitAllocationV2> SelectedAllocations);
public sealed record BiddingSplitBasketV2(string BiddingRequestId, BiddingRequestStatus EffectiveStatus,
    DateTimeOffset ServerTimeUtc, DateTimeOffset AwardDeadlineUtc, string Algorithm, string ScoringAlgorithm,
    BiddingRankingFactors EffectiveWeights, int RequestedItemCount, string EligibleCandidateCount,
    IReadOnlyList<string> MissingEligibleRequestItemIds, BiddingSplitOptionV2? LowestCostRecommendation,
    BiddingSplitOptionV2? BestValueRecommendation, BiddingSplitOptionV2? SingleSupplierRecommendation,
    BiddingSplitOptionV2? MultiSupplierRecommendation, BiddingSplitBasketSearch Search,
    string Explanation, IReadOnlyList<string> Limitations)
{
    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static BiddingSplitOptionV2? Map(BiddingSplitBasketRecommendation? option) => option is null ? null : new(
        option.RecommendationType, option.CompleteBasket, option.OptimizationStatus, option.OptimalityProven,
        option.NegotiatedTotal, option.WeightedScore, option.DistinctSupplierCount,
        option.SelectedAllocations.Select(item => new BiddingSplitAllocationV2(Id(item.BiddingRequestItemId),
            Id(item.SupplierBidId), Id(item.SupplierBidItemId), item.SupplierBusinessName, item.ProductName,
            item.Quantity, item.NegotiatedUnitPrice, item.NegotiatedLineTotal, item.WeightedScore)).ToArray());
    public static BiddingSplitBasketV2 From(BiddingSplitBasketResponse value) => new(
        Id(value.BiddingRequestId), value.EffectiveStatus, value.ServerTimeUtc, value.AwardDeadlineUtc,
        value.Algorithm, value.ScoringAlgorithm, value.EffectiveWeights, value.RequestedItemCount,
        Id(value.EligibleCandidateCount), value.MissingEligibleRequestItemIds.Select(Id).ToArray(),
        Map(value.LowestCostRecommendation), Map(value.BestValueRecommendation), Map(value.SingleSupplierRecommendation),
        Map(value.MultiSupplierRecommendation), value.Search, value.Explanation, value.Limitations);
}
