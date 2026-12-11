using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingTimelineQuery : IValidatableObject
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new ValidationResult("The requested page offset is too large.", [nameof(Page)]);
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<BiddingTimelineEventType>))]
public enum BiddingTimelineEventType
{
    RequestCreated = 1,
    RequestPublished,
    BiddingOpened,
    QuotationSubmitted,
    QuotationRevised,
    QuotationWithdrawn,
    DeadlineExtended,
    BiddingClosed,
    RequestCancelled,
    AwardConfirmed,
    AwardWindowExpired
}

[JsonConverter(typeof(JsonStringEnumConverter<BiddingTimelineEventSource>))]
public enum BiddingTimelineEventSource { Persisted, Derived }

[JsonConverter(typeof(JsonStringEnumConverter<BiddingTimelineMilestoneType>))]
public enum BiddingTimelineMilestoneType { ScheduledOpening, BiddingDeadline, CalculatedAwardDeadline }

public sealed record BiddingTimelineEvent(BiddingTimelineEventType EventType, DateTimeOffset OccurredAtUtc,
    BiddingTimelineEventSource EventSource, string Title, string Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActorRole,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? QuotationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RevisionNumber,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ExtensionNumber,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? PreviousEndAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? NewEndAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ExtensionMinutes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Guid>? GeneratedOrderIds { get; init; }
}

public sealed record BiddingTimelineMilestone(BiddingTimelineMilestoneType MilestoneType, DateTimeOffset ExpectedAtUtc);

public sealed record BiddingTimelineResponse(long BiddingRequestId, BiddingRequestStatus EffectiveStatus,
    DateTimeOffset ServerTimeUtc, IReadOnlyList<BiddingTimelineEvent> HistoricalEvents,
    IReadOnlyList<BiddingTimelineMilestone> UpcomingMilestones, int Page, int PageSize, long TotalEventCount,
    string AwardDeadlineInformation);
