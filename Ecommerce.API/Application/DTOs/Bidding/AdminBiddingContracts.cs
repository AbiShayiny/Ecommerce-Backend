using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public record AdminBiddingDateRange : IValidatableObject
{
    public DateTimeOffset? CreatedFromUtc { get; init; }
    public DateTimeOffset? CreatedBeforeUtc { get; init; }

    public virtual IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (CreatedFromUtc >= CreatedBeforeUtc)
            yield return new("The start must precede the exclusive end.", [nameof(CreatedFromUtc), nameof(CreatedBeforeUtc)]);
    }
}

public sealed record AdminBiddingListQuery : AdminBiddingDateRange
{
    [Range(1, int.MaxValue)] public int Page { get; init; } = 1;
    [Range(1, 100)] public int PageSize { get; init; } = 25;
    [Range(1, long.MaxValue)] public long? RequestId { get; init; }
    [Range(1, int.MaxValue)] public int? BuyerId { get; init; }
    [EnumDataType(typeof(BiddingRequestStatus))] public BiddingRequestStatus? Status { get; init; }
    [StringLength(100)] public string? Search { get; init; }

    public override IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        foreach (var error in base.Validate(context))
            yield return error;
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new("The requested page offset is too large.", [nameof(Page)]);
    }
}

public sealed record AdminBiddingRequestSummary(long Id, int BuyerId, string? BuyerName, string Title,
    BiddingRequestStatus EffectiveStatus, DateTimeOffset CreatedAtUtc, DateTimeOffset? PublishedAtUtc,
    DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc, int ActiveQuotationCount, int WithdrawnQuotationCount,
    Guid? AwardId);

public sealed record AdminBiddingRequestPage(DateTimeOffset ServerTimeUtc, int Page, int PageSize, long TotalCount,
    IReadOnlyList<AdminBiddingRequestSummary> Requests);
public sealed record AdminBiddingQuotation(long Id, int SupplierId, string SupplierBusinessName, SupplierBidStatus Status,
    int RevisionNumber, decimal NegotiatedTotal, DateTimeOffset SubmittedAtUtc, DateTimeOffset? WithdrawnAtUtc);
public sealed record AdminBiddingExtension(int Number, DateTimeOffset PreviousDeadlineUtc, DateTimeOffset NewDeadlineUtc,
    int Minutes, string Reason, DateTimeOffset CreatedAtUtc);
public sealed record AdminBiddingRequestDetails(int BuyerId, string? BuyerName, string Title, string DeliveryLocation,
    decimal? TargetBudget, string? CancellationReason, IReadOnlyList<BiddingComparisonRequirement> RequestedItems,
    BiddingLifecycleResponse Lifecycle, IReadOnlyList<AdminBiddingExtension> Extensions,
    IReadOnlyList<AdminBiddingQuotation> Quotations, BiddingAwardResponse? Award);
public sealed record AdminBiddingDashboard(DateTimeOffset ServerTimeUtc, long TotalRequests, long Draft, long Scheduled,
    long Open, long Closed, long Cancelled, long Awarded, long Expired, long TotalQuotations, long ActiveQuotations,
    long WithdrawnQuotations, long GeneratedOrders, IReadOnlyList<AdminBiddingMerchandiseTotal> AwardedMerchandiseTotals);
public sealed record AdminBiddingMerchandiseTotal(string Currency, decimal Total);
