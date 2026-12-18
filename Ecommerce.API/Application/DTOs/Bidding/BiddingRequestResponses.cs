using Ecommerce_Backend.Domain.Entities.Bidding;
using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingRequestItemResponse(long Id, int CategoryId, int? ReferenceProductId,
    string ProductName, int Quantity, string Specifications, decimal? TargetBudget, int DisplayOrder);

public sealed record BiddingRequestResponse(long Id, long? SettingsVersionId, string Title,
    string DeliveryLocation, decimal? TargetBudget, BiddingRequestStatus Status, int? DurationMinutes,
    DateTimeOffset? RequestedStartAtUtc, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
    DateTimeOffset? PublishedAtUtc, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? CancelledAtUtc, string? CancellationReason, byte[] RowVersion,
    IReadOnlyList<BiddingRequestItemResponse> Items);

public sealed record BiddingRequestSummary(long Id, string Title, BiddingRequestStatus Status,
    int ItemCount, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, DateTimeOffset? StartAtUtc,
    DateTimeOffset? EndAtUtc);

public sealed record BiddingRequestPage(IReadOnlyList<BiddingRequestSummary> Items, int Page, int PageSize, int TotalCount);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExtendBiddingRequest
{
    [System.ComponentModel.DataAnnotations.Range(1, ReverseBiddingSettingsVersion.MaximumAllowedMinutes)]
    public int ExtensionMinutes { get; init; }

    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.MinLength(8)]
    [System.ComponentModel.DataAnnotations.MaxLength(8)]
    public byte[] RowVersion { get; init; } = [];
}

public sealed record BiddingRequestExtensionResponse(
    long Id, long BiddingRequestId, int ExtensionNumber, int ExtensionMinutes,
    DateTimeOffset PreviousEndAtUtc, DateTimeOffset NewEndAtUtc,
    DateTimeOffset CreatedAtUtc, int ExtensionCount, int TotalExtensionMinutes,
    byte[] RequestRowVersion);

public enum BiddingRequestExtensionOutcome { Success, Missing, Invalid, Conflict }

public sealed record BiddingRequestExtensionResult(
    BiddingRequestExtensionOutcome Outcome, BiddingRequestExtensionResponse? Extension = null,
    string? Error = null);
