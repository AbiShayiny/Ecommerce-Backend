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
