using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BuyerBiddingOffersQuery
{
    [Range(1, 100_000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;
}

public sealed record BuyerOfferItemSummary(long BiddingRequestItemId, int Quantity);
internal sealed record BuyerOfferItemSummaryWithOffer(long OfferId, BuyerOfferItemSummary Item);

public sealed record BuyerReceivedOfferSummary(
    long Id, BiddingOfferStatus Status, string Currency, decimal TotalAmount,
    int SubmittedItemCount, IReadOnlyList<BuyerOfferItemSummary> Items,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

public sealed record BuyerReceivedOffersPage(
    long BiddingRequestId, BiddingRequestStatus RequestStatus,
    DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
    IReadOnlyList<BuyerReceivedOfferSummary> Offers, int Page, int PageSize,
    int TotalCount, int TotalPages);

public sealed record BuyerReceivedOfferItemDetail(
    long BiddingRequestItemId, int RequestedQuantity, int OfferedQuantity,
    decimal UnitPrice, decimal LineTotal);

public sealed record BuyerReceivedOfferDetail(
    long Id, long BiddingRequestId, BiddingOfferStatus Status,
    string Currency, decimal TotalAmount, DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc, IReadOnlyList<BuyerReceivedOfferItemDetail> Items);

public sealed record BuyerOfferItemQuote(
    long OfferId, BiddingOfferStatus Status, string Currency,
    int OfferedQuantity, decimal UnitPrice, decimal LineTotal,
    bool QuantityCompatible);

public sealed record BuyerOfferItemComparison(
    long BiddingRequestItemId, int RequestedQuantity,
    IReadOnlyList<BuyerOfferCurrencyGroup> CompatibleQuotesByCurrency,
    IReadOnlyList<BuyerOfferItemQuote> IncompatibleQuantityQuotes);

public sealed record BuyerOfferCurrencyGroup(
    string Currency, IReadOnlyList<BuyerOfferItemQuote> Quotes);

public sealed record BuyerBiddingOfferComparison(
    long BiddingRequestId, BiddingRequestStatus RequestStatus,
    DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
    IReadOnlyList<BuyerOfferItemComparison> Items);

public enum BuyerOfferReadOutcome
{
    Success,
    BuyerIneligible,
    RequestNotFound,
    RequestNotClosed,
    OfferNotFound
}

public sealed record BuyerOfferReadResult(
    BuyerOfferReadOutcome Outcome,
    BuyerReceivedOffersPage? Page = null,
    BuyerReceivedOfferDetail? Detail = null,
    BuyerBiddingOfferComparison? Comparison = null);
