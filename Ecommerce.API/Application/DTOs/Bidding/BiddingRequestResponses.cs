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

// Versioned read contract: identifiers remain exact for JavaScript clients.
public sealed record BiddingRequestSummaryV2(string Id, string Title, BiddingRequestStatus Status,
    int ItemCount, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, DateTimeOffset? StartAtUtc,
    DateTimeOffset? EndAtUtc);
public sealed record BiddingRequestPageV2(IReadOnlyList<BiddingRequestSummaryV2> Items, int Page, int PageSize, int TotalCount)
{
    public static BiddingRequestPageV2 From(BiddingRequestPage page) => new(
        page.Items.Select(item => new BiddingRequestSummaryV2(
            item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), item.Title, item.Status,
            item.ItemCount, item.CreatedAtUtc, item.UpdatedAtUtc, item.StartAtUtc, item.EndAtUtc)).ToArray(),
        page.Page, page.PageSize, page.TotalCount);
}

public sealed record BiddingRequestItemV2(string Id, int CategoryId, int? ReferenceProductId,
    string ProductName, int Quantity, string Specifications, decimal? TargetBudget, int DisplayOrder);
public sealed record BiddingRequestDetailV2(string Id, string? SettingsVersionId, string Title,
    string DeliveryLocation, decimal? TargetBudget, BiddingRequestStatus Status, int? DurationMinutes,
    DateTimeOffset? RequestedStartAtUtc, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
    DateTimeOffset? PublishedAtUtc, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? CancelledAtUtc, string? CancellationReason, byte[] RowVersion,
    IReadOnlyList<BiddingRequestItemV2> Items)
{
    public static BiddingRequestDetailV2 From(BiddingRequestResponse value) => new(
        value.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        value.SettingsVersionId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        value.Title, value.DeliveryLocation, value.TargetBudget, value.Status, value.DurationMinutes,
        value.RequestedStartAtUtc, value.StartAtUtc, value.EndAtUtc, value.PublishedAtUtc,
        value.CreatedAtUtc, value.UpdatedAtUtc, value.CancelledAtUtc, value.CancellationReason, value.RowVersion,
        value.Items.Select(item => new BiddingRequestItemV2(item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            item.CategoryId, item.ReferenceProductId, item.ProductName, item.Quantity, item.Specifications,
            item.TargetBudget, item.DisplayOrder)).ToArray());
}

public sealed record BiddingExtensionResponseV2(string BiddingRequestId, BiddingRequestStatus Status,
    int ExtensionNumber, int ExtensionMinutes, DateTimeOffset PreviousEndAtUtc, DateTimeOffset NewEndAtUtc,
    DateTimeOffset? AwardDeadlineUtc, int ExtensionsUsed, int ExtensionsRemaining, string Reason,
    DateTimeOffset ExtendedAtUtc, byte[] RowVersion)
{
    public static BiddingExtensionResponseV2 From(BiddingExtensionResponse value) => new(
        value.BiddingRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture), value.Status,
        value.ExtensionNumber, value.ExtensionMinutes, value.PreviousEndAtUtc, value.NewEndAtUtc,
        value.AwardDeadlineUtc, value.ExtensionsUsed, value.ExtensionsRemaining, value.Reason,
        value.ExtendedAtUtc, value.RowVersion);
}
