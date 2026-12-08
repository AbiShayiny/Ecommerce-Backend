namespace Ecommerce_Backend.Application.DTOs.Bidding;

public enum BiddingOfferSubmissionOutcome
{
    Created,
    SupplierIneligible,
    OpportunityNotFound,
    OpportunityNotOpen,
    InvalidItems,
    Duplicate,
    CurrencyUnavailable,
    InvalidOffer
}

public sealed record BiddingOfferSubmissionResult(
    BiddingOfferSubmissionOutcome Outcome, BiddingOfferResponse? Offer = null);

public sealed record BiddingOfferSubmissionLine(long BiddingRequestItemId, decimal UnitPrice);