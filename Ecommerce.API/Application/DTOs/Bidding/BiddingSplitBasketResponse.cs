using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

[JsonConverter(typeof(JsonStringEnumConverter<BiddingSplitBasketStatus>))]
public enum BiddingSplitBasketStatus { Optimal, FeasibleUnproven, Infeasible, Undetermined }

[JsonConverter(typeof(JsonStringEnumConverter<BiddingSplitBasketType>))]
public enum BiddingSplitBasketType { LowestCost, BestValue, SingleSupplier, MultiSupplier }

public sealed record BiddingSplitBasketAllocation(long BiddingRequestItemId, long SupplierBidId, long SupplierBidItemId,
    int LatestRevisionNumber, byte[] QuotationRowVersion, string SupplierBusinessName, int OfferedProductId,
    string ProductName, int Quantity, decimal NegotiatedUnitPrice, decimal NegotiatedLineTotal,
    int WarrantyMonths, int DeliveryDays, decimal? WeightedScore);

public sealed record BiddingSplitBasketSupplierGroup(string SupplierBusinessName, long SupplierBidId,
    decimal NegotiatedTotal, IReadOnlyList<long> BiddingRequestItemIds);

public sealed record BiddingSplitBasketRecommendation(BiddingSplitBasketType RecommendationType,
    bool CompleteBasket, BiddingSplitBasketStatus OptimizationStatus, bool OptimalityProven,
    decimal NegotiatedTotal, decimal? WeightedScore, int DistinctSupplierCount, decimal BasketCoveragePercentage,
    decimal? SavingsAmount, decimal? SavingsPercentage, IReadOnlyList<BiddingSplitBasketAllocation> SelectedAllocations,
    IReadOnlyList<BiddingSplitBasketSupplierGroup> SupplierGroups);

public sealed record BiddingSplitBasketSearch(bool Complete, bool CandidateLimitReached, bool SearchLimitReached,
    int CandidateLimit, int SearchAttemptsPerObjective, int RetainedCandidateCount,
    BiddingSplitBasketStatus LowestCostStatus, BiddingSplitBasketStatus BestValueStatus,
    BiddingSplitBasketStatus MultiSupplierStatus);

public sealed record BiddingSplitBasketResponse(long BiddingRequestId, BiddingRequestStatus EffectiveStatus,
    DateTimeOffset ServerTimeUtc, DateTimeOffset AwardDeadlineUtc, byte[] RequestRowVersion, string Algorithm,
    string ScoringAlgorithm, BiddingRankingFactors EffectiveWeights, int RequestedItemCount, long EligibleCandidateCount,
    IReadOnlyList<long> MissingEligibleRequestItemIds, BiddingSplitBasketRecommendation? LowestCostRecommendation,
    BiddingSplitBasketRecommendation? BestValueRecommendation, BiddingSplitBasketRecommendation? SingleSupplierRecommendation,
    BiddingSplitBasketRecommendation? MultiSupplierRecommendation, BiddingSplitBasketSearch Search,
    string Explanation, IReadOnlyList<string> Limitations);
