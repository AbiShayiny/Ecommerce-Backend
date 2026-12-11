namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingComparisonRequestV2(string Id, string Title,
    Ecommerce_Backend.Domain.Entities.Bidding.BiddingRequestStatus Status, DateTimeOffset? StartAtUtc,
    DateTimeOffset? EndAtUtc, decimal? TargetBudget, int TotalRequestedItemCount, int TotalActiveQuotationCount);
public sealed record BiddingComparisonRequirementV2(string Id, string ProductName, int CategoryId, int Quantity,
    string Specifications, decimal? TargetBudget);
public sealed record BiddingComparisonOfferV2(string BiddingRequestItemId, int ProductId, string ProductName,
    int Quantity, decimal UnitPrice, decimal LineTotal, int WarrantyMonths, int DeliveryDays, string? Specifications, string? Terms);
public sealed record BiddingComparisonQuotationV2(string Id, int SupplierId, string SupplierBusinessName,
    int RevisionNumber, decimal TotalAmount, string? Terms, DateTimeOffset SubmittedAtUtc, DateTimeOffset RevisedAtUtc,
    int CoveredItemCount, decimal BasketCoveragePercentage, bool CoversCompleteBasket,
    IReadOnlyList<string> UncoveredRequestItemIds, IReadOnlyList<BiddingComparisonOfferV2> Items);
public sealed record BiddingComparisonResponseV2(BiddingComparisonRequestV2 Request,
    IReadOnlyList<BiddingComparisonRequirementV2> RequestItems, IReadOnlyList<BiddingComparisonQuotationV2> Quotations,
    int Page, int PageSize)
{
    public static BiddingComparisonResponseV2 From(BiddingComparisonResponse value) => new(
        new(value.Request.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), value.Request.Title,
            value.Request.Status, value.Request.StartAtUtc, value.Request.EndAtUtc, value.Request.TargetBudget,
            value.Request.TotalRequestedItemCount, value.Request.TotalActiveQuotationCount),
        value.RequestItems.Select(item => new BiddingComparisonRequirementV2(
            item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), item.ProductName, item.CategoryId,
            item.Quantity, item.Specifications, item.TargetBudget)).ToArray(),
        value.Quotations.Select(quote => new BiddingComparisonQuotationV2(
            quote.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), quote.SupplierId, quote.SupplierBusinessName,
            quote.RevisionNumber, quote.TotalAmount, quote.Terms, quote.SubmittedAtUtc, quote.RevisedAtUtc,
            quote.CoveredItemCount, quote.BasketCoveragePercentage, quote.CoversCompleteBasket,
            quote.UncoveredRequestItemIds.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray(),
            quote.Items.Select(item => new BiddingComparisonOfferV2(
                item.BiddingRequestItemId.ToString(System.Globalization.CultureInfo.InvariantCulture), item.ProductId,
                item.ProductName, item.Quantity, item.UnitPrice, item.LineTotal, item.WarrantyMonths, item.DeliveryDays,
                item.Specifications, item.Terms)).ToArray())).ToArray(), value.Page, value.PageSize);
}

public sealed record BiddingAwardLineV2(string BiddingRequestItemId, string SupplierBidId, string SupplierBidItemId,
    int RevisionNumber, int ProductId, string ProductName, int Quantity, decimal UnitPrice, decimal LineTotal);
public sealed record BiddingAwardSupplierV2(int SupplierId, string SupplierBusinessName, Guid OrderId,
    decimal MerchandiseTotal, IReadOnlyList<BiddingAwardLineV2> Items);
public sealed record BiddingAwardResponseV2(Guid AwardId, string BiddingRequestId, DateTimeOffset AwardedAtUtc,
    string Currency, decimal MerchandiseTotal, IReadOnlyList<BiddingAwardSupplierV2> Suppliers)
{
    public static BiddingAwardResponseV2 From(BiddingAwardResponse value) => new(value.AwardId,
        value.BiddingRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture), value.AwardedAtUtc,
        value.Currency, value.MerchandiseTotal, value.Suppliers.Select(supplier => new BiddingAwardSupplierV2(
            supplier.SupplierId, supplier.SupplierBusinessName, supplier.OrderId, supplier.MerchandiseTotal,
            supplier.Items.Select(item => new BiddingAwardLineV2(
                item.BiddingRequestItemId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                item.SupplierBidId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                item.SupplierBidItemId.ToString(System.Globalization.CultureInfo.InvariantCulture), item.RevisionNumber,
                item.ProductId, item.ProductName, item.Quantity, item.UnitPrice, item.LineTotal)).ToArray())).ToArray());
}

public sealed record BiddingGeneratedOrdersV2(Guid AwardId, string BiddingRequestId,
    IReadOnlyList<Ecommerce_Backend.Application.DTOs.Order.OrderDetailsResponse> Orders)
{
    public static BiddingGeneratedOrdersV2 From(BiddingGeneratedOrders value) => new(value.AwardId,
        value.BiddingRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture), value.Orders);
}
