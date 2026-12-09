using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingComparisonQuery : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 50)]
    public int PageSize { get; init; } = 25;

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new ValidationResult("The requested page offset is too large.", [nameof(Page)]);
    }
}

public sealed record BiddingComparisonRequest(long Id, string Title, BiddingRequestStatus Status,
    DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc, decimal? TargetBudget, int TotalRequestedItemCount,
    int TotalActiveQuotationCount);

public sealed record BiddingComparisonRequirement(long Id, string ProductName, int CategoryId, int Quantity,
    string Specifications, decimal? TargetBudget);

public sealed record BiddingComparisonOffer(long BiddingRequestItemId, int ProductId, string ProductName,
    int Quantity, decimal UnitPrice, decimal LineTotal, int WarrantyMonths, int DeliveryDays,
    string? Specifications, string? Terms);

public sealed record BiddingComparisonQuotation(long Id, int SupplierId, string SupplierBusinessName,
    int RevisionNumber, decimal TotalAmount, string? Terms, DateTimeOffset SubmittedAtUtc, DateTimeOffset RevisedAtUtc,
    int CoveredItemCount, decimal BasketCoveragePercentage, bool CoversCompleteBasket,
    IReadOnlyList<long> UncoveredRequestItemIds, IReadOnlyList<BiddingComparisonOffer> Items);

public sealed record BiddingComparisonResponse(BiddingComparisonRequest Request,
    IReadOnlyList<BiddingComparisonRequirement> RequestItems, IReadOnlyList<BiddingComparisonQuotation> Quotations,
    int Page, int PageSize);
