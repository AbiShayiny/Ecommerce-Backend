using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingAwardEligibilityQuery : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    internal int Offset => (int)(((long)Page - 1) * PageSize);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new ValidationResult("The requested page offset is too large.", [nameof(Page)]);
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<BiddingAwardEligibilityReason>))]
public enum BiddingAwardEligibilityReason
{
    SupplierUnavailable,
    ProductUnavailable,
    ProductOwnershipMismatch,
    InsufficientStock,
    AggregateStockInsufficient,
    InvalidQuotationItem,
    InvalidNegotiatedPrice
}

public sealed record BiddingAwardEligibleItem(long BiddingRequestItemId, long SupplierBidItemId,
    int OfferedProductId, string? ProductName, int? RequestedQuantity, int OfferedQuantity,
    decimal NegotiatedUnitPrice, decimal NegotiatedLineTotal, int WarrantyMonths, int DeliveryDays,
    bool IsEligible, IReadOnlyList<BiddingAwardEligibilityReason> ReasonCodes);

public sealed record BiddingAwardEligibleQuotation(long SupplierBidId, string SupplierBusinessName,
    int LatestRevisionNumber, byte[] QuotationRowVersion, decimal NegotiatedTotal,
    int RequestedItemCount, int CoveredItemCount, int EligibleCoveredItemCount,
    decimal BasketCoveragePercentage, decimal EligibleBasketCoveragePercentage, bool CoversCompleteBasket,
    bool IsWholeQuotationStockFeasible, bool IsCompleteBasketEligible,
    IReadOnlyList<BiddingAwardEligibleItem> Items, IReadOnlyList<BiddingAwardEligibilityReason> ReasonCodes);

// EligibleQuotationCount counts quotations with at least one individually eligible line.
public sealed record BiddingAwardEligibilityResponse(long BiddingRequestId, BiddingRequestStatus EffectiveStatus,
    DateTimeOffset ServerTimeUtc, DateTimeOffset BiddingEndAtUtc, DateTimeOffset AwardDeadlineUtc,
    long SecondsUntilAwardDeadline, long SettingsVersionId, byte[] RequestRowVersion,
    IReadOnlyList<BiddingComparisonRequirement> RequestedItems, int TotalActiveQuotationCount,
    int EligibleQuotationCount, int CompleteBasketEligibleQuotationCount,
    IReadOnlyList<long> MissingEligibleRequestItemIds, int Page, int PageSize,
    IReadOnlyList<BiddingAwardEligibleQuotation> Quotations, string? Information);
