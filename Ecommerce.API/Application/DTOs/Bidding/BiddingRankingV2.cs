using System.Globalization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingRankedQuotationV2(int Rank, string SupplierBidId, string SupplierBusinessName,
    int RevisionNumber, int? OfferedProductId, string? OfferedProductName, decimal? NegotiatedUnitPrice,
    decimal NegotiatedTotal, decimal WarrantyMonths, int DeliveryDays, decimal BasketCoveragePercentage,
    BiddingRankingFactors CriterionScores, decimal WeightedScore)
{
    public static BiddingRankedQuotationV2 From(BiddingRankedQuotation value) => new(value.Rank,
        value.SupplierBidId.ToString(CultureInfo.InvariantCulture), value.SupplierBusinessName, value.RevisionNumber,
        value.OfferedProductId, value.OfferedProductName, value.NegotiatedUnitPrice, value.NegotiatedTotal,
        value.WarrantyMonths, value.DeliveryDays, value.BasketCoveragePercentage, value.CriterionScores, value.WeightedScore);
}

public sealed record BiddingItemRankingV2(string BiddingRequestItemId, string ProductName, int RequestedQuantity,
    int EligibleOfferCount, IReadOnlyList<BiddingRankedQuotationV2> Offers);

public sealed record BiddingRankingResponseV2(string BiddingRequestId, BiddingRequestStatus Status,
    BiddingRankingFactors EffectiveWeights, string Algorithm, int TotalActiveQuotationCount, int ResultLimit,
    BiddingRankingExplanation Explanation, IReadOnlyList<BiddingItemRankingV2> ItemRankings,
    int CompleteBasketQuotationCount, IReadOnlyList<BiddingRankedQuotationV2> CompleteBasketRankings)
{
    public static BiddingRankingResponseV2 From(BiddingRankingResponse value) => new(
        value.BiddingRequestId.ToString(CultureInfo.InvariantCulture), value.Status, value.EffectiveWeights,
        value.Algorithm, value.TotalActiveQuotationCount, value.ResultLimit, value.Explanation,
        value.ItemRankings.Select(item => new BiddingItemRankingV2(
            item.BiddingRequestItemId.ToString(CultureInfo.InvariantCulture), item.ProductName,
            item.RequestedQuantity, item.EligibleOfferCount, item.Offers.Select(BiddingRankedQuotationV2.From).ToArray())).ToArray(),
        value.CompleteBasketQuotationCount, value.CompleteBasketRankings.Select(BiddingRankedQuotationV2.From).ToArray());
}
