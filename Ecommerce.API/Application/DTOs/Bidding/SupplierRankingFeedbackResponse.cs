using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record SupplierRankingPerformance(string RankBand, string ComparableOfferCountBand,
    string PriceBand, string WarrantyBand, string DeliveryBand);

public sealed record SupplierRankingFeedback(bool FeedbackAvailable, string Message,
    SupplierRankingPerformance? Performance);

public sealed record SupplierRankingItemFeedback(long BiddingRequestItemId, int OfferedProductId,
    string OfferedProductName, int Quantity, decimal NegotiatedUnitPrice, decimal NegotiatedTotal,
    int WarrantyMonths, int DeliveryDays, SupplierRankingFeedback Feedback);

public sealed record SupplierRankingFeedbackResponse(long SupplierBidId, long BiddingRequestId, int RevisionNumber,
    BiddingRequestStatus RequestStatus, SupplierBidStatus QuotationStatus, string Algorithm,
    BiddingRankingFactors FixedWeights, decimal OwnQuotationTotal, decimal BasketCoveragePercentage,
    bool FeedbackAvailable, string Message, IReadOnlyList<SupplierRankingItemFeedback> ItemFeedback,
    SupplierRankingFeedback? CompleteBasketFeedback, IReadOnlyList<string> ImprovementSuggestions,
    string Explanation);

public sealed record SupplierRankingItemFeedbackV2(string BiddingRequestItemId, int OfferedProductId,
    string OfferedProductName, int Quantity, decimal NegotiatedUnitPrice, decimal NegotiatedTotal,
    int WarrantyMonths, int DeliveryDays, SupplierRankingFeedback Feedback);

public sealed record SupplierRankingFeedbackResponseV2(string SupplierBidId, string BiddingRequestId, int RevisionNumber,
    BiddingRequestStatus RequestStatus, SupplierBidStatus QuotationStatus, string Algorithm,
    BiddingRankingFactors FixedWeights, decimal OwnQuotationTotal, decimal BasketCoveragePercentage,
    bool FeedbackAvailable, string Message, IReadOnlyList<SupplierRankingItemFeedbackV2> ItemFeedback,
    SupplierRankingFeedback? CompleteBasketFeedback, IReadOnlyList<string> ImprovementSuggestions, string Explanation)
{
    public static SupplierRankingFeedbackResponseV2 From(SupplierRankingFeedbackResponse value) => new(
        value.SupplierBidId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        value.BiddingRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture), value.RevisionNumber,
        value.RequestStatus, value.QuotationStatus, value.Algorithm, value.FixedWeights, value.OwnQuotationTotal,
        value.BasketCoveragePercentage, value.FeedbackAvailable, value.Message,
        value.ItemFeedback.Select(item => new SupplierRankingItemFeedbackV2(
            item.BiddingRequestItemId.ToString(System.Globalization.CultureInfo.InvariantCulture), item.OfferedProductId,
            item.OfferedProductName, item.Quantity, item.NegotiatedUnitPrice, item.NegotiatedTotal,
            item.WarrantyMonths, item.DeliveryDays, item.Feedback)).ToArray(),
        value.CompleteBasketFeedback, value.ImprovementSuggestions, value.Explanation);
}
