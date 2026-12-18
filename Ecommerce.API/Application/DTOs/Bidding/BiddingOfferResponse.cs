using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.DTOs.Bidding;

public sealed record BiddingOfferItemResponse(
    long BiddingRequestItemId, int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record BiddingOfferResponse(
    long Id, long BiddingRequestId, BiddingOfferStatus Status, decimal TotalAmount,
    string Currency, DateTimeOffset CreatedAtUtc, byte[] RowVersion,
    IReadOnlyList<BiddingOfferItemResponse> Items);