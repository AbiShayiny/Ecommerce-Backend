using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record SupplierBiddingOffersQuery
{
    public const int MaximumPageSize = 100;

    [Range(1, 100_000)]
    public int Page { get; init; } = 1;

    [Range(1, MaximumPageSize)]
    public int PageSize { get; init; } = 20;
}

public sealed record SupplierBiddingOfferSummary(
    long Id, long BiddingRequestId, BiddingOfferStatus Status, decimal TotalAmount,
    string Currency, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    BiddingRequestStatus RequestStatus, DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc);

public sealed record SupplierBiddingOffersPage(
    IReadOnlyList<SupplierBiddingOfferSummary> Items, int Page, int PageSize,
    int TotalCount, int TotalPages);

public sealed record SupplierBiddingOfferDetail(
    long Id, long BiddingRequestId, BiddingOfferStatus Status, decimal TotalAmount,
    string Currency, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    byte[] RowVersion, BiddingRequestStatus RequestStatus,
    DateTimeOffset? StartAtUtc, DateTimeOffset? EndAtUtc,
    IReadOnlyList<BiddingOfferItemResponse> Items);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateBiddingOfferRequest
{
    [Required, MinLength(1), MaxLength(BiddingRequest.ItemLimit)]
    public SubmitBiddingOfferItemRequest[] Items { get; init; } = [];

    [Required, MinLength(8), MaxLength(8)]
    public byte[] RowVersion { get; init; } = [];
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WithdrawBiddingOfferRequest
{
    [Required, MinLength(8), MaxLength(8)]
    public byte[] RowVersion { get; init; } = [];
}

public enum BiddingOfferMutationOutcome
{
    Updated,
    Withdrawn,
    SupplierIneligible,
    OfferNotFound,
    OpportunityNotOpen,
    InvalidItems,
    InvalidState,
    ConcurrencyConflict,
    InvalidOffer
}

public sealed record BiddingOfferMutationResult(
    BiddingOfferMutationOutcome Outcome, SupplierBiddingOfferDetail? Offer = null);
