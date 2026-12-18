namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class ReverseBiddingSettingsVersion
{
    public const int MaximumAllowedMinutes = 525_600;
    public const int MaximumAllowedExtensions = 1_000;
    public const int ChangeReasonMaxLength = 500;

    private ReverseBiddingSettingsVersion() { }

    public long Id { get; private set; }
    public long? PreviousVersionId { get; private set; }
    public int MinimumDurationMinutes { get; private set; }
    public int MaximumDurationMinutes { get; private set; }
    public int DefaultDurationMinutes { get; private set; }
    public int AwardWindowMinutes { get; private set; }
    public bool AllowScheduledBidding { get; private set; }
    public bool AllowExtensions { get; private set; }
    public int MaximumExtensions { get; private set; }
    public int MaximumExtensionMinutes { get; private set; }
    public bool EnableDeadlineReminders { get; private set; }
    public int ReminderBeforeMinutes { get; private set; }
    public DateTimeOffset EffectiveAtUtc { get; private set; }
    public Guid? ChangedByAdminUserId { get; private set; }
    public string ChangeReason { get; private set; } = null!;

    public static ReverseBiddingSettingsVersion CreateSuccessor(
        long previousVersionId, int minimumDurationMinutes, int maximumDurationMinutes,
        int defaultDurationMinutes, int awardWindowMinutes, bool allowScheduledBidding,
        bool allowExtensions, int maximumExtensions, int maximumExtensionMinutes,
        bool enableDeadlineReminders, int reminderBeforeMinutes, DateTimeOffset effectiveAtUtc,
        Guid adminUserId, string changeReason) => new()
    {
        PreviousVersionId = previousVersionId,
        MinimumDurationMinutes = minimumDurationMinutes,
        MaximumDurationMinutes = maximumDurationMinutes,
        DefaultDurationMinutes = defaultDurationMinutes,
        AwardWindowMinutes = awardWindowMinutes,
        AllowScheduledBidding = allowScheduledBidding,
        AllowExtensions = allowExtensions,
        MaximumExtensions = maximumExtensions,
        MaximumExtensionMinutes = maximumExtensionMinutes,
        EnableDeadlineReminders = enableDeadlineReminders,
        ReminderBeforeMinutes = reminderBeforeMinutes,
        EffectiveAtUtc = effectiveAtUtc,
        ChangedByAdminUserId = adminUserId,
        ChangeReason = changeReason
    };
}
