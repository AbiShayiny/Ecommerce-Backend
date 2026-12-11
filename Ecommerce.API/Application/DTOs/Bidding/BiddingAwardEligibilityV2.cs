using System.Globalization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingEligibleLineV2(string BiddingRequestItemId, string SupplierBidItemId,
    string? ProductName, int OfferedQuantity, decimal NegotiatedUnitPrice, decimal NegotiatedLineTotal,
    bool IsEligible, IReadOnlyList<BiddingAwardEligibilityReason> ReasonCodes);
public sealed record BiddingEligibleQuoteV2(string SupplierBidId, string SupplierBusinessName,
    int LatestRevisionNumber, decimal NegotiatedTotal, bool IsCompleteBasketEligible,
    IReadOnlyList<BiddingEligibleLineV2> Items, IReadOnlyList<BiddingAwardEligibilityReason> ReasonCodes);
public sealed record BiddingAwardEligibilityV2(string BiddingRequestId, BiddingRequestStatus EffectiveStatus,
    DateTimeOffset ServerTimeUtc, DateTimeOffset AwardDeadlineUtc, int TotalActiveQuotationCount,
    int EligibleQuotationCount, int CompleteBasketEligibleQuotationCount, IReadOnlyList<string> MissingEligibleRequestItemIds,
    int Page, int PageSize, IReadOnlyList<BiddingEligibleQuoteV2> Quotations, string? Information)
{
    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);
    public static BiddingAwardEligibilityV2 From(BiddingAwardEligibilityResponse value) => new(
        Id(value.BiddingRequestId), value.EffectiveStatus, value.ServerTimeUtc, value.AwardDeadlineUtc,
        value.TotalActiveQuotationCount, value.EligibleQuotationCount, value.CompleteBasketEligibleQuotationCount,
        value.MissingEligibleRequestItemIds.Select(Id).ToArray(), value.Page, value.PageSize,
        value.Quotations.Select(q => new BiddingEligibleQuoteV2(Id(q.SupplierBidId), q.SupplierBusinessName,
            q.LatestRevisionNumber, q.NegotiatedTotal, q.IsCompleteBasketEligible,
            q.Items.Select(i => new BiddingEligibleLineV2(Id(i.BiddingRequestItemId), Id(i.SupplierBidItemId),
                i.ProductName, i.OfferedQuantity, i.NegotiatedUnitPrice, i.NegotiatedLineTotal,
                i.IsEligible, i.ReasonCodes)).ToArray(), q.ReasonCodes)).ToArray(), value.Information);
}
