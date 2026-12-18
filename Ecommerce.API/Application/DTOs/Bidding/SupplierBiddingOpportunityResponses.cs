using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record SupplierBiddingOpportunityItemResponse(
    long Id, int CategoryId, string CategoryName, int Quantity);

public sealed record SupplierBiddingOpportunityResponse(
    long Id, BiddingRequestStatus Status, DateTimeOffset StartAtUtc, DateTimeOffset EndAtUtc,
    IReadOnlyList<SupplierBiddingOpportunityItemResponse> Items);

public sealed record SupplierBiddingOpportunityPage(
    IReadOnlyList<SupplierBiddingOpportunityResponse> Items,
    int Page, int PageSize, int TotalCount, int TotalPages);