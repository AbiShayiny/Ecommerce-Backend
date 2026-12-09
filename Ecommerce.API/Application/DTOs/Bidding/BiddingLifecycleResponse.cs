using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingLifecycleTimestamps(DateTimeOffset CreatedAtUtc, DateTimeOffset? PublishedAtUtc,
    DateTimeOffset? RequestedStartAtUtc, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
    DateTimeOffset? CancelledAtUtc, DateTimeOffset? AwardDeadlineUtc)
{
    public DateTimeOffset? AwardedAtUtc { get; init; }
    public DateTimeOffset? ExpiredAtUtc { get; init; }
}

public sealed record BiddingLifecycleCountdowns(long? SecondsUntilStart, long? SecondsUntilClose,
    long? SecondsUntilAwardDeadline);

public sealed record BiddingLifecycleSettings(long SettingsVersionId, int MinimumDurationMinutes,
    int MaximumDurationMinutes, int DefaultDurationMinutes, bool AllowScheduledBidding, bool AllowExtensions,
    int MaximumExtensions, int MaximumExtensionMinutes, int AwardWindowMinutes, bool EnableDeadlineReminders,
    int ReminderBeforeMinutes);

public sealed record BiddingLifecycleQuotationCounts(int ActiveQuotationCount, int WithdrawnQuotationCount)
{
    public int TotalQuotationCount => ActiveQuotationCount + WithdrawnQuotationCount;
}

public sealed record BiddingLifecycleActions(bool CanEditDraft, bool CanDeleteDraft, bool CanPublish,
    bool CanCancel, bool CanCompare, bool CanViewRanking, string? DraftActionsUnavailableReason,
    string? CancellationUnavailableReason, string? ComparisonUnavailableReason);

public sealed record BiddingLifecycleFutureActions(bool ExtensionSubmissionAvailable, bool AwardSubmissionAvailable,
    string Information)
{
    public bool AwardEligibilityAvailable { get; init; }
}

public sealed record BiddingLifecycleExtensions(int ExtensionsUsed, int? ExtensionsRemaining,
    int? MaximumExtensions, int? MaximumExtensionMinutes, string? UnavailableReason);

public sealed record BiddingLifecycleResponse(long BiddingRequestId, BiddingRequestStatus Status,
    DateTimeOffset ServerTimeUtc, int? DurationMinutes, long? TotalEffectiveDurationMinutes, byte[] RowVersion, BiddingLifecycleTimestamps Timestamps,
    BiddingLifecycleCountdowns Countdowns, BiddingLifecycleSettings? PinnedSettings,
    BiddingLifecycleQuotationCounts Quotations, BiddingLifecycleActions Actions,
    BiddingLifecycleFutureActions FutureActions, BiddingLifecycleExtensions Extensions);
