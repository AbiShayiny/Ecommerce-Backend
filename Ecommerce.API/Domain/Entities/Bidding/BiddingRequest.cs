using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Domain.Entities.Bidding;

[JsonConverter(typeof(JsonStringEnumConverter<BiddingRequestStatus>))]
public enum BiddingRequestStatus
{
    Draft = 0,
    Scheduled = 1,
    Open = 2,
    Closed = 3,
    Cancelled = 4,
    Awarded = 5,
    Expired = 6
}

public sealed class BiddingRequest
{
    public const int TitleLimit = 200;
    public const int DeliveryLocationLimit = 500;
    public const int ItemLimit = 25;
    public const decimal MaximumBudget = 9999999999999999.99m;

    private BiddingRequest() { }

    public BiddingRequest(int buyerId, DateTimeOffset now)
    {
        BuyerId = buyerId;
        CreatedAtUtc = UpdatedAtUtc = now;
    }

    public long Id { get; private set; }
    public int BuyerId { get; private set; }
    public long? SettingsVersionId { get; private set; }
    public string Title { get; private set; } = null!;
    public string DeliveryLocation { get; private set; } = null!;
    public decimal? TargetBudget { get; private set; }
    public BiddingRequestStatus Status { get; private set; }
    public int? DurationMinutes { get; private set; }
    public DateTimeOffset? RequestedStartAtUtc { get; private set; }
    public DateTimeOffset? StartAtUtc { get; private set; }
    public DateTimeOffset? EndAtUtc { get; private set; }
    public DateTimeOffset? PublishedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public string? CancellationReason { get; private set; }
    public int ExtensionCount { get; private set; }
    public int TotalExtensionMinutes { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public ICollection<BiddingRequestItem> Items { get; } = new List<BiddingRequestItem>();

    public BiddingRequestStatus StatusAt(DateTimeOffset now) =>
        EffectiveStatusAt(Status, StartAtUtc, EndAtUtc, now);

    public static BiddingRequestStatus EffectiveStatusAt(
        BiddingRequestStatus status, DateTimeOffset? startAtUtc,
        DateTimeOffset? endAtUtc, DateTimeOffset now)
    {
        if (status is not (BiddingRequestStatus.Scheduled or BiddingRequestStatus.Open))
            return status;

        if (endAtUtc is DateTimeOffset end && end <= now)
            return BiddingRequestStatus.Closed;

        return startAtUtc is DateTimeOffset start && start > now
            ? BiddingRequestStatus.Scheduled
            : BiddingRequestStatus.Open;
    }

    public bool CanAcceptBidsAt(DateTimeOffset now) => StatusAt(now) == BiddingRequestStatus.Open;

    internal void Edit(string title, string deliveryLocation, decimal? budget, int? duration,
        DateTimeOffset? requestedStart, DateTimeOffset now)
    {
        Title = title;
        DeliveryLocation = deliveryLocation;
        TargetBudget = budget;
        DurationMinutes = duration;
        RequestedStartAtUtc = requestedStart;
        UpdatedAtUtc = now;
    }

    internal void Publish(long settingsVersionId, int duration, DateTimeOffset start,
        DateTimeOffset end, DateTimeOffset now)
    {
        SettingsVersionId = settingsVersionId;
        Status = start > now ? BiddingRequestStatus.Scheduled : BiddingRequestStatus.Open;
        DurationMinutes = duration;
        StartAtUtc = start;
        EndAtUtc = end;
        PublishedAtUtc = UpdatedAtUtc = now;
    }

    internal void Cancel(string reason, DateTimeOffset now)
    {
        Status = BiddingRequestStatus.Cancelled;
        CancellationReason = reason;
        CancelledAtUtc = UpdatedAtUtc = now;
    }

    internal DateTimeOffset ExtendDeadline(int extensionMinutes, DateTimeOffset now)
    {
        if (extensionMinutes <= 0 || EndAtUtc is not DateTimeOffset currentEnd ||
            extensionMinutes > int.MaxValue - TotalExtensionMinutes || ExtensionCount == int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(extensionMinutes));
        if (currentEnd > DateTimeOffset.MaxValue.AddMinutes(-extensionMinutes))
            throw new ArgumentOutOfRangeException(nameof(extensionMinutes), "The extended deadline is outside the supported range.");

        var newEnd = currentEnd.AddMinutes(extensionMinutes).ToUniversalTime();
        ExtensionCount++;
        TotalExtensionMinutes += extensionMinutes;
        EndAtUtc = newEnd;
        UpdatedAtUtc = now.ToUniversalTime();
        return newEnd;
    }

    internal void MarkAwarded(DateTimeOffset now)
    {
        if (StatusAt(now) != BiddingRequestStatus.Closed)
            throw new InvalidOperationException("Only a closed bidding request can be awarded.");
        Status = BiddingRequestStatus.Awarded;
        UpdatedAtUtc = now.ToUniversalTime();
    }
}
