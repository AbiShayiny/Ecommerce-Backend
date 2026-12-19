using Ecommerce_Backend.Application.DTOs.Order;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

// Read models for the Buyer "v2" bidding views and Admin bidding oversight.
// Identifiers are serialized as strings because the frontend treats Int64 values as opaque tokens.

public sealed record BiddingTimestampsResponse(
    DateTimeOffset CreatedAtUtc, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc, DateTimeOffset? AwardDeadlineUtc);

public sealed record BiddingQuotationCounts(int ActiveQuotationCount, int WithdrawnQuotationCount);

public sealed record BiddingPinnedSettings(string SettingsVersionId);

public sealed record BuyerBiddingLifecycleResponse(
    string BiddingRequestId, string Status, DateTimeOffset ServerTimeUtc, BiddingTimestampsResponse Timestamps,
    BiddingPinnedSettings? PinnedSettings, BiddingQuotationCounts Quotations);

public sealed record BiddingTimelineEvent(
    string EventType, DateTimeOffset OccurredAtUtc, string EventSource, string Title, string Description,
    string? ActorRole, string? QuotationId, int? RevisionNumber, int? ExtensionNumber,
    DateTimeOffset? PreviousEndAtUtc, DateTimeOffset? NewEndAtUtc, int? ExtensionMinutes, string? Reason,
    IReadOnlyList<string>? GeneratedOrderIds);

public sealed record BiddingMilestone(string MilestoneType, DateTimeOffset ExpectedAtUtc);

public sealed record BiddingTimelineResponse(
    string BiddingRequestId, string EffectiveStatus, DateTimeOffset ServerTimeUtc,
    IReadOnlyList<BiddingTimelineEvent> HistoricalEvents, IReadOnlyList<BiddingMilestone> UpcomingMilestones,
    int Page, int PageSize, int TotalEventCount, string AwardDeadlineInformation);

public sealed record RankedOffer(
    string SupplierBidId, string SupplierBusinessName, int Rank, decimal WeightedScore, decimal NegotiatedTotal);

public sealed record ItemRanking(
    string BiddingRequestItemId, string ProductName, int EligibleOfferCount, IReadOnlyList<RankedOffer> Offers);

public sealed record BuyerBiddingRankingResponse(
    string BiddingRequestId, string Algorithm, int TotalActiveQuotationCount, int ResultLimit,
    IReadOnlyList<ItemRanking> ItemRankings, IReadOnlyList<RankedOffer> CompleteBasketRankings);

public sealed record BuyerGeneratedOrdersResponse(
    string AwardId, string BiddingRequestId, IReadOnlyList<OrderDetailsResponse> Orders);

public sealed record SplitAllocation(
    string BiddingRequestItemId, string SupplierBidId, string SupplierBidItemId, string SupplierBusinessName,
    string ProductName, int Quantity, decimal NegotiatedLineTotal);

public sealed record SplitOption(
    string RecommendationType, string OptimizationStatus, bool OptimalityProven, decimal NegotiatedTotal,
    IReadOnlyList<SplitAllocation> SelectedAllocations);

public sealed record BuyerSplitBasketResponse(
    string BiddingRequestId, string Explanation, IReadOnlyList<string> Limitations,
    IReadOnlyList<string> MissingEligibleRequestItemIds, SplitOption? LowestCostRecommendation,
    SplitOption? BestValueRecommendation, SplitOption? SingleSupplierRecommendation,
    SplitOption? MultiSupplierRecommendation);

public sealed record EligibilityItem(
    string BiddingRequestItemId, string SupplierBidItemId, string? ProductName, int OfferedQuantity,
    decimal NegotiatedUnitPrice, decimal NegotiatedLineTotal, bool IsEligible, IReadOnlyList<string> ReasonCodes);

public sealed record EligibilityQuotation(
    string SupplierBidId, string SupplierBusinessName, int LatestRevisionNumber, decimal NegotiatedTotal,
    bool IsCompleteBasketEligible, IReadOnlyList<string> ReasonCodes, IReadOnlyList<EligibilityItem> Items);

public sealed record BuyerAwardEligibilityResponse(
    string BiddingRequestId, string EffectiveStatus, DateTimeOffset ServerTimeUtc, DateTimeOffset? AwardDeadlineUtc,
    int TotalActiveQuotationCount, int EligibleQuotationCount, int CompleteBasketEligibleQuotationCount,
    IReadOnlyList<string> MissingEligibleRequestItemIds, int Page, int PageSize,
    IReadOnlyList<EligibilityQuotation> Quotations, string? Information);

public sealed record ComparisonRequestHeader(
    string Id, string Title, string Status, int TotalRequestedItemCount, int TotalActiveQuotationCount);

public sealed record ComparisonRequestItem(string Id, string ProductName, int Quantity);

public sealed record ComparisonQuotationItem(
    string BiddingRequestItemId, string ProductName, int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record ComparisonQuotation(
    string Id, string SupplierBusinessName, int RevisionNumber, decimal TotalAmount, int CoveredItemCount,
    bool CoversCompleteBasket, IReadOnlyList<ComparisonQuotationItem> Items);

public sealed record BuyerOfferComparisonV2Response(
    ComparisonRequestHeader Request, IReadOnlyList<ComparisonRequestItem> RequestItems,
    IReadOnlyList<ComparisonQuotation> Quotations, int Page, int PageSize);

public sealed record AwardSupplierItem(
    string BiddingRequestItemId, string SupplierBidId, string SupplierBidItemId, int ProductId, string ProductName,
    int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record AwardSupplier(
    int SupplierId, string SupplierBusinessName, string OrderId, decimal MerchandiseTotal,
    IReadOnlyList<AwardSupplierItem> Items);

public sealed record BuyerBiddingAwardV2Response(
    string AwardId, string BiddingRequestId, DateTimeOffset AwardedAtUtc, string Currency, decimal MerchandiseTotal,
    IReadOnlyList<AwardSupplier> Suppliers);

// ---- Admin ----

public sealed record AdminBiddingRequestSummary(
    string Id, int BuyerId, string? BuyerName, string Title, string EffectiveStatus, DateTimeOffset CreatedAtUtc,
    DateTimeOffset? PublishedAtUtc, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
    int ActiveQuotationCount, int WithdrawnQuotationCount, string? AwardId);

public sealed record AdminBiddingRequestPage(
    DateTimeOffset ServerTimeUtc, int Page, int PageSize, int TotalCount, IReadOnlyList<AdminBiddingRequestSummary> Requests);

public sealed record CurrencyTotal(string Currency, decimal Total);

public sealed record AdminBiddingDashboardResponse(
    DateTimeOffset ServerTimeUtc, int TotalRequests, int Draft, int Scheduled, int Open, int Closed, int Cancelled,
    int Awarded, int Expired, int TotalQuotations, int ActiveQuotations, int WithdrawnQuotations, int GeneratedOrders,
    IReadOnlyList<CurrencyTotal> AwardedMerchandiseTotals);

public sealed record AdminRequestedItem(
    string Id, string ProductName, int CategoryId, int Quantity, string Specifications, decimal? TargetBudget);

public sealed record AdminLifecycleTimestamps(
    DateTimeOffset CreatedAtUtc, DateTimeOffset? PublishedAtUtc, DateTimeOffset? RequestedStartAtUtc,
    DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc, DateTimeOffset? CancelledAtUtc,
    DateTimeOffset? AwardDeadlineUtc, DateTimeOffset? AwardedAtUtc, DateTimeOffset? ExpiredAtUtc);

public sealed record AdminQuotationTotals(int ActiveQuotationCount, int WithdrawnQuotationCount, int TotalQuotationCount);

public sealed record AdminFutureActions(bool ExtensionSubmissionAvailable, bool AwardSubmissionAvailable, string Information);

public sealed record AdminExtensionPolicy(
    int ExtensionsUsed, int? ExtensionsRemaining, int? MaximumExtensions, int? MaximumExtensionMinutes,
    string? UnavailableReason);

public sealed record AdminLifecycle(
    string BiddingRequestId, string Status, string RowVersion, AdminLifecycleTimestamps Timestamps,
    AdminQuotationTotals Quotations, AdminFutureActions FutureActions, AdminExtensionPolicy Extensions);

public sealed record AdminExtensionRecord(
    int Number, DateTimeOffset PreviousDeadlineUtc, DateTimeOffset NewDeadlineUtc, int Minutes, string Reason,
    DateTimeOffset CreatedAtUtc);

public sealed record AdminQuotation(
    string Id, int SupplierId, string SupplierBusinessName, string Status, int RevisionNumber, decimal NegotiatedTotal,
    DateTimeOffset SubmittedAtUtc, DateTimeOffset? WithdrawnAtUtc);

public sealed record AdminAwardItem(string BiddingRequestItemId, string SupplierBidId, string SupplierBidItemId);

public sealed record AdminAwardSupplier(int SupplierId, string OrderId, IReadOnlyList<AdminAwardItem> Items);

public sealed record AdminAward(
    string AwardId, string BiddingRequestId, DateTimeOffset AwardedAtUtc, string Currency, decimal MerchandiseTotal,
    IReadOnlyList<AdminAwardSupplier> Suppliers);

public sealed record AdminBiddingDetailsResponse(
    int BuyerId, string? BuyerName, string Title, string DeliveryLocation, decimal? TargetBudget,
    string? CancellationReason, IReadOnlyList<AdminRequestedItem> RequestedItems, AdminLifecycle Lifecycle,
    IReadOnlyList<AdminExtensionRecord> Extensions, IReadOnlyList<AdminQuotation> Quotations, AdminAward? Award);
