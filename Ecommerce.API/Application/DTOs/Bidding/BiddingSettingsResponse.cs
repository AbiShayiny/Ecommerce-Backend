namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingSettingsResponse
{
    public required int MinimumDurationMinutes { get; init; }
    public required int MaximumDurationMinutes { get; init; }
    public required int DefaultDurationMinutes { get; init; }
    public required int AwardWindowMinutes { get; init; }
    public required bool AllowScheduledBidding { get; init; }
    public required bool AllowExtensions { get; init; }
    public required int MaximumExtensions { get; init; }
    public required int MaximumExtensionMinutes { get; init; }
    public required bool EnableDeadlineReminders { get; init; }
    public required int ReminderBeforeMinutes { get; init; }
}

public sealed record AdminBiddingSettingsResponse(
    long Id, DateTimeOffset EffectiveAtUtc, Guid? ChangedByAdminUserId, string ChangeReason,
    BiddingSettingsResponse Settings);
