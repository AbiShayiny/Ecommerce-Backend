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
