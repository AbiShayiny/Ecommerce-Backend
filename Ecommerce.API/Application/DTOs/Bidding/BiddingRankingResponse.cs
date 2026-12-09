using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public record BiddingRankingPreferences : IValidatableObject
{
    [Range(typeof(decimal), "0", "100")]
    public decimal PriceWeight { get; init; } = 60m;

    [Range(typeof(decimal), "0", "100")]
    public decimal WarrantyWeight { get; init; } = 25m;

    [Range(typeof(decimal), "0", "100")]
    public decimal DeliveryWeight { get; init; } = 15m;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (PriceWeight == 0 && WarrantyWeight == 0 && DeliveryWeight == 0)
            yield return new ValidationResult("At least one ranking weight must be positive.",
                [nameof(PriceWeight), nameof(WarrantyWeight), nameof(DeliveryWeight)]);
    }
}

public sealed record BiddingRankingQuery : BiddingRankingPreferences
{
    [Range(1, 50)]
    public int ResultLimit { get; init; } = 25;
}

public sealed record BiddingRankingFactors(decimal Price, decimal Warranty, decimal Delivery);

public sealed record BiddingRankingExplanation(string Price, string Warranty, string Delivery,
    string BasketAggregation, string Ties, string Eligibility);

public sealed record BiddingRankedQuotation(int Rank, long SupplierBidId, string SupplierBusinessName,
    int RevisionNumber, int? OfferedProductId, string? OfferedProductName, decimal? NegotiatedUnitPrice,
    decimal NegotiatedTotal, decimal WarrantyMonths, int DeliveryDays, decimal BasketCoveragePercentage,
    BiddingRankingFactors CriterionScores, decimal WeightedScore);

public sealed record BiddingItemRanking(long BiddingRequestItemId, string ProductName, int RequestedQuantity,
    int EligibleOfferCount, IReadOnlyList<BiddingRankedQuotation> Offers);

public sealed record BiddingRankingResponse(long BiddingRequestId, BiddingRequestStatus Status,
    BiddingRankingFactors EffectiveWeights, string Algorithm, int TotalActiveQuotationCount, int ResultLimit,
    BiddingRankingExplanation Explanation, IReadOnlyList<BiddingItemRanking> ItemRankings,
    int CompleteBasketQuotationCount, IReadOnlyList<BiddingRankedQuotation> CompleteBasketRankings);
