using Ecommerce_Backend.Domain.Entities.Bidding;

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
