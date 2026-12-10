namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record AdminBiddingQuotationV2(string Id, int SupplierId, string SupplierBusinessName,
    Ecommerce_Backend.Domain.Entities.Bidding.SupplierBidStatus Status, int RevisionNumber, decimal NegotiatedTotal,
    DateTimeOffset SubmittedAtUtc, DateTimeOffset? WithdrawnAtUtc);

public sealed record AdminBiddingLifecycleSettingsV2(string SettingsVersionId, int MinimumDurationMinutes,
    int MaximumDurationMinutes, int DefaultDurationMinutes, bool AllowScheduledBidding, bool AllowExtensions,
    int MaximumExtensions, int MaximumExtensionMinutes, int AwardWindowMinutes, bool EnableDeadlineReminders,
    int ReminderBeforeMinutes);

public sealed record AdminBiddingLifecycleV2(string BiddingRequestId,
    Ecommerce_Backend.Domain.Entities.Bidding.BiddingRequestStatus Status, DateTimeOffset ServerTimeUtc,
    int? DurationMinutes, long? TotalEffectiveDurationMinutes, byte[] RowVersion,
    BiddingLifecycleTimestamps Timestamps, BiddingLifecycleCountdowns Countdowns,
    AdminBiddingLifecycleSettingsV2? PinnedSettings, BiddingLifecycleQuotationCounts Quotations,
    BiddingLifecycleActions Actions, BiddingLifecycleFutureActions FutureActions,
    BiddingLifecycleExtensions Extensions)
{
    public static AdminBiddingLifecycleV2 From(BiddingLifecycleResponse value) => new(
        value.BiddingRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture), value.Status,
        value.ServerTimeUtc, value.DurationMinutes, value.TotalEffectiveDurationMinutes, value.RowVersion,
        value.Timestamps, value.Countdowns, value.PinnedSettings is { } settings ? new(
            settings.SettingsVersionId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            settings.MinimumDurationMinutes, settings.MaximumDurationMinutes, settings.DefaultDurationMinutes,
            settings.AllowScheduledBidding, settings.AllowExtensions, settings.MaximumExtensions,
            settings.MaximumExtensionMinutes, settings.AwardWindowMinutes, settings.EnableDeadlineReminders,
            settings.ReminderBeforeMinutes) : null,
        value.Quotations, value.Actions, value.FutureActions, value.Extensions);
}

public sealed record AdminBiddingRequestDetailsV2(int BuyerId, string? BuyerName, string Title, string DeliveryLocation,
    decimal? TargetBudget, string? CancellationReason, IReadOnlyList<BiddingComparisonRequirementV2> RequestedItems,
    AdminBiddingLifecycleV2 Lifecycle, IReadOnlyList<AdminBiddingExtension> Extensions,
    IReadOnlyList<AdminBiddingQuotationV2> Quotations, BiddingAwardResponseV2? Award)
{
    public static AdminBiddingRequestDetailsV2 From(AdminBiddingRequestDetails value) => new(value.BuyerId,
        value.BuyerName, value.Title, value.DeliveryLocation, value.TargetBudget, value.CancellationReason,
        value.RequestedItems.Select(item => new BiddingComparisonRequirementV2(
            item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), item.ProductName, item.CategoryId,
            item.Quantity, item.Specifications, item.TargetBudget)).ToArray(), AdminBiddingLifecycleV2.From(value.Lifecycle),
        value.Extensions, value.Quotations.Select(quote => new AdminBiddingQuotationV2(
            quote.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), quote.SupplierId,
            quote.SupplierBusinessName, quote.Status, quote.RevisionNumber, quote.NegotiatedTotal,
            quote.SubmittedAtUtc, quote.WithdrawnAtUtc)).ToArray(),
        value.Award is { } award ? BiddingAwardResponseV2.From(award) : null);
}

public sealed record BiddingTimelineEventV2(BiddingTimelineEventType EventType,
    DateTimeOffset OccurredAtUtc, BiddingTimelineEventSource EventSource,
    string Title, string Description, string? ActorRole, string? QuotationId, int? RevisionNumber,
    int? ExtensionNumber, DateTimeOffset? PreviousEndAtUtc, DateTimeOffset? NewEndAtUtc, int? ExtensionMinutes,
    string? Reason, IReadOnlyList<Guid>? GeneratedOrderIds)
{
    public static BiddingTimelineEventV2 From(BiddingTimelineEvent value) => new(value.EventType,
        value.OccurredAtUtc, value.EventSource, value.Title, value.Description, value.ActorRole,
        value.QuotationId?.ToString(System.Globalization.CultureInfo.InvariantCulture), value.RevisionNumber,
        value.ExtensionNumber, value.PreviousEndAtUtc, value.NewEndAtUtc, value.ExtensionMinutes, value.Reason,
        value.GeneratedOrderIds);
}

public sealed record BiddingTimelineResponseV2(string BiddingRequestId,
    Ecommerce_Backend.Domain.Entities.Bidding.BiddingRequestStatus EffectiveStatus, DateTimeOffset ServerTimeUtc,
    IReadOnlyList<BiddingTimelineEventV2> HistoricalEvents, IReadOnlyList<BiddingTimelineMilestone> UpcomingMilestones,
    int Page, int PageSize, long TotalEventCount, string AwardDeadlineInformation)
{
    public static BiddingTimelineResponseV2 From(BiddingTimelineResponse value) => new(
        value.BiddingRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture), value.EffectiveStatus,
        value.ServerTimeUtc, value.HistoricalEvents.Select(BiddingTimelineEventV2.From).ToArray(),
        value.UpcomingMilestones, value.Page, value.PageSize, value.TotalEventCount, value.AwardDeadlineInformation);
}
