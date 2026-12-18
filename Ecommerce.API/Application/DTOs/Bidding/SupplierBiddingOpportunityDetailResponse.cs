using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record SupplierBiddingOpportunityDetailResponse(
    long Id, BiddingRequestStatus Status, DateTimeOffset StartAtUtc, DateTimeOffset EndAtUtc,
    IReadOnlyList<SupplierBiddingOpportunityItemResponse> Items);
