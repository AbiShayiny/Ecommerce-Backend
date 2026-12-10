using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record SupplierBiddingPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
public sealed record SupplierRequestSummary(long Id, string Title,
    DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc, int ItemCount, int ApplicableItemCount);
public sealed record SupplierRequestItem(long Id, int CategoryId, int? ReferenceProductId, string ProductName,
    int Quantity, string Specifications, decimal? TargetBudget, bool CanQuote);
public sealed record SupplierRequestDetail(SupplierRequestSummary Request, decimal? TargetBudget,
    IReadOnlyList<SupplierRequestItem> Items, SupplierBidResponse? OwnBid);
public sealed record SupplierBidItemResponse(long Id, long BiddingRequestItemId, int ProductId, int Quantity,
    decimal UnitPrice, decimal LineTotal, int WarrantyMonths, int DeliveryDays, string? Specifications, string? Terms);
public sealed record SupplierBidResponse(long Id, long BiddingRequestId, string RequestTitle, DateTimeOffset? RequestDeadlineUtc,
    BiddingRequestStatus RequestStatus, SupplierBidStatus Status, decimal TotalAmount, string? Terms, DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc, DateTimeOffset? WithdrawnAtUtc, string? WithdrawalReason, int RevisionNumber,
    byte[] RowVersion, IReadOnlyList<SupplierBidItemResponse> Items);

public sealed record SupplierRequestSummaryV2(string Id, string Title, DateTimeOffset? StartAtUtc,
    DateTimeOffset? EndAtUtc, int ItemCount, int ApplicableItemCount);
public sealed record SupplierRequestItemV2(string Id, int CategoryId, int? ReferenceProductId, string ProductName,
    int Quantity, string Specifications, decimal? TargetBudget, bool CanQuote);
public sealed record SupplierRequestDetailV2(SupplierRequestSummaryV2 Request, decimal? TargetBudget,
    IReadOnlyList<SupplierRequestItemV2> Items, SupplierBidResponseV2? OwnBid)
{
    public static SupplierRequestDetailV2 From(SupplierRequestDetail value) => new(
        new(value.Request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), value.Request.Title,
            value.Request.StartAtUtc, value.Request.EndAtUtc, value.Request.ItemCount, value.Request.ApplicableItemCount),
        value.TargetBudget, value.Items.Select(item => new SupplierRequestItemV2(
            item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), item.CategoryId, item.ReferenceProductId,
            item.ProductName, item.Quantity, item.Specifications, item.TargetBudget, item.CanQuote)).ToArray(),
        value.OwnBid is null ? null : SupplierBidResponseV2.From(value.OwnBid));
}
public sealed record SupplierBidItemResponseV2(string Id, string BiddingRequestItemId, int ProductId, int Quantity,
    decimal UnitPrice, decimal LineTotal, int WarrantyMonths, int DeliveryDays, string? Specifications, string? Terms);
public sealed record SupplierBidResponseV2(string Id, string BiddingRequestId, string RequestTitle,
    DateTimeOffset? RequestDeadlineUtc, BiddingRequestStatus RequestStatus, SupplierBidStatus Status,
    decimal TotalAmount, string? Terms, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? WithdrawnAtUtc, string? WithdrawalReason, int RevisionNumber, byte[] RowVersion,
    IReadOnlyList<SupplierBidItemResponseV2> Items)
{
    public static SupplierBidResponseV2 From(SupplierBidResponse value) => new(
        value.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        value.BiddingRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture), value.RequestTitle,
        value.RequestDeadlineUtc, value.RequestStatus, value.Status, value.TotalAmount, value.Terms,
        value.CreatedAtUtc, value.UpdatedAtUtc, value.WithdrawnAtUtc, value.WithdrawalReason, value.RevisionNumber,
        value.RowVersion, value.Items.Select(item => new SupplierBidItemResponseV2(
            item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            item.BiddingRequestItemId.ToString(System.Globalization.CultureInfo.InvariantCulture), item.ProductId,
            item.Quantity, item.UnitPrice, item.LineTotal, item.WarrantyMonths, item.DeliveryDays,
            item.Specifications, item.Terms)).ToArray());
}
